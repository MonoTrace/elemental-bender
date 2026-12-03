"""웹캠(또는 영상/Jester 프레임 폴더) → MediaPipe 한 손 21점 → 학습한 LSTM → 동작 판정 → (선택) UDP.

학습 때와 똑같이 맞추는 것:
  - 12fps로 솎기 (Jester가 12fps)          - 최근 16프레임
  - 누락 프레임은 직전 값으로 채움            - jester_preprocess.features() 그대로 사용
  - jester_lstm.norm.npz 의 평균·표준편차로 표준화
오발동 방지: 같은 동작이 확률 --threshold 이상으로 --confirm 번 연속 나올 때만 확정, 확정 후 --cooldown 초 동안 무시.
손이 버퍼의 절반 이상에서 안 보이면 판정하지 않음(= NONE).

사용 예
  python realtime_lstm.py                          # 웹캠 0번, 화면 표시, UDP 끔
  python realtime_lstm.py --udp                    # Unity로 원소 전송 (UDP v1: element만)
  python realtime_lstm.py --frames ~/Downloads/jester/mini/20bn-jester-v1/145175 --no-preview   # Jester 영상 1개 시험
"""
import argparse
import time
from collections import deque
from pathlib import Path

import numpy as np

from jester_preprocess import CLASSES, GAME, SEQ, features

HERE = Path(__file__).resolve().parent
JESTER_FPS = 12


class LSTMRecognizer:
    def __init__(self, model_path, threshold=0.8, confirm=3, cooldown=1.2):
        import tensorflow as tf
        self.model = tf.keras.models.load_model(model_path)
        norm = np.load(Path(model_path).with_suffix('.norm.npz'))
        self.mean, self.std = norm['mean'], norm['std']
        self.threshold, self.confirm, self.cooldown = threshold, confirm, cooldown
        self.buffer = deque(maxlen=SEQ)       # 각 원소: (21,2) 좌표 또는 None
        self.streak_class, self.streak = None, 0
        self.last_fire = -1e9

    def push(self, t, points, aspect):
        """points: (21,2) 정규화 좌표 또는 None. 확정된 동작 이름을 돌려주거나 None."""
        self.buffer.append(points)
        self.last_probs = None
        if len(self.buffer) < SEQ or sum(p is not None for p in self.buffer) < SEQ // 2:
            self.streak = 0
            return None
        seq, last = [], None
        first = next(p for p in self.buffer if p is not None)
        for p in self.buffer:                  # 앞쪽 누락은 첫 검출값, 이후 누락은 직전 값
            last = p if p is not None else (last if last is not None else first)
            seq.append(last)
        _, full = features(np.array(seq, dtype=np.float32), aspect)
        x = ((full - self.mean) / self.std)[None].astype(np.float32)
        probs = self.model(x, training=False).numpy()[0]
        self.last_probs = probs
        k = int(probs.argmax())
        if GAME[k] == 'NONE' or probs[k] < self.threshold:
            self.streak_class, self.streak = None, 0
            return None
        self.streak = self.streak + 1 if k == self.streak_class else 1
        self.streak_class = k
        if self.streak >= self.confirm and t - self.last_fire >= self.cooldown:
            self.last_fire, self.streak = t, 0
            self.buffer.clear()                # 같은 동작이 이어서 두 번 잡히지 않게
            return CLASSES[k]
        return None


def make_detector(model_path):
    import mediapipe as mp
    options = mp.tasks.vision.HandLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_path=str(model_path)),
        running_mode=mp.tasks.vision.RunningMode.VIDEO, num_hands=1,
        min_hand_detection_confidence=0.3, min_hand_presence_confidence=0.3, min_tracking_confidence=0.3)
    return mp.tasks.vision.HandLandmarker.create_from_options(options)


def frame_source(args, all_frames=False):
    """(t초, BGR 프레임)을 12fps 간격으로 내보낸다.

    all_frames=True 이면 카메라의 모든 프레임을 (t, 프레임, keep)으로 내보낸다.
    keep=True 인 프레임만 12fps 간격이라 인식에 쓰고, 나머지는 화면 표시용이다.
    """
    import cv2
    if args.frames:                            # Jester 프레임 폴더: 이미 12fps
        for i, path in enumerate(sorted(Path(args.frames).expanduser().glob('*.jpg'))):
            img = cv2.imread(str(path))
            img = cv2.resize(img, None, fx=args.scale, fy=args.scale, interpolation=cv2.INTER_CUBIC)
            yield (i / JESTER_FPS, img, True) if all_frames else (i / JESTER_FPS, img)
        return
    cap = cv2.VideoCapture(args.video if args.video else args.camera)
    if not cap.isOpened():
        raise RuntimeError('입력을 열 수 없습니다. 카메라 권한/번호나 영상 경로를 확인하세요.')
    fps = cap.get(cv2.CAP_PROP_FPS) if args.video else 0
    start, next_t, i = time.monotonic(), 0.0, 0
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                if i == 0 and not args.video:
                    raise RuntimeError('카메라에서 화면을 한 장도 못 읽었습니다. macOS 설정 > 개인정보 보호 및 보안 > 카메라에서 '
                                       '이 프로그램을 실행한 앱(터미널/Claude)을 허용했는지, 또는 --camera 1 을 시도하세요.')
                break
            t = i / fps if args.video else time.monotonic() - start
            i += 1
            keep = t + 1e-6 >= next_t          # 30fps → 12fps 솎기
            if keep:
                next_t += 1 / JESTER_FPS
                if t - next_t > 1 / JESTER_FPS:  # 한참 밀렸으면 몰아서 따라잡지 말고 지금부터 다시
                    next_t = t + 1 / JESTER_FPS
            if all_frames:
                yield t, frame, keep
            elif keep:
                yield t, frame
    finally:
        cap.release()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--model', default=str(HERE.parent / 'data' / 'jester_lstm.keras'))
    ap.add_argument('--camera', type=int, default=0)
    ap.add_argument('--video', help='웹캠 대신 녹화 영상')
    ap.add_argument('--frames', help='Jester 프레임 폴더 (시험용)')
    ap.add_argument('--scale', type=float, default=2, help='--frames 사용 시 확대 배율 (전처리와 동일하게 2)')
    ap.add_argument('--threshold', type=float, default=0.8)
    ap.add_argument('--confirm', type=int, default=3)
    ap.add_argument('--cooldown', type=float, default=1.2)
    ap.add_argument('--udp', action='store_true', help='Unity로 원소 전송 (127.0.0.1:5055, UDP v1)')
    ap.add_argument('--no-preview', action='store_true')
    args = ap.parse_args()

    import cv2
    rec = LSTMRecognizer(args.model, args.threshold, args.confirm, args.cooldown)
    sender = None
    if args.udp:
        from transport import Sender
        sender = Sender()
    fired, last_log, shown, shown_until = [], -1, '', 0
    with make_detector(HERE / 'models' / 'hand_landmarker.task') as detector:
        import mediapipe as mp
        for t, frame in frame_source(args):
            rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
            res = detector.detect_for_video(mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb), int(t * 1000))
            pts = np.array([[p.x, p.y] for p in res.hand_landmarks[0]], np.float32) if res.hand_landmarks else None
            name = rec.push(t, pts, frame.shape[1] / frame.shape[0])
            if name:
                game = GAME[CLASSES.index(name)]           # 예: FIRE_ATTACK
                fired.append((round(t, 2), name, game))
                print(f'{t:7.2f}s  ★ {name:30} → {game}', flush=True)
                shown, shown_until = game, t + 1.0
                if sender:
                    element, action = game.split('_')
                    sender.send(element, 1, action=action, gesture=name,
                                confidence=round(float(rec.last_probs.max()), 3))
            elif sender:
                sender.send('NONE', 0 if pts is None else 1)
            if rec.last_probs is not None and t - last_log >= 1:
                k = int(rec.last_probs.argmax())
                print(f'{t:7.2f}s  hand={"O" if pts is not None else "-"}  top={CLASSES[k]} {rec.last_probs[k]:.2f}', flush=True)
                last_log = t
            if not args.no_preview:
                view = frame.copy()
                if pts is not None:
                    for x, y in pts:
                        cv2.circle(view, (int(x * view.shape[1]), int(y * view.shape[0])), 3, (0, 255, 180), -1)
                if not args.frames and not args.video:
                    view = cv2.flip(view, 1)               # 거울 표시 (인식 좌표는 원본 그대로)
                cv2.putText(view, shown if t < shown_until else '-', (20, 40), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (0, 255, 255), 2)
                cv2.imshow('LSTM gesture (Q: quit)', view)
                if cv2.waitKey(1) & 0xff == ord('q'):
                    break
    if sender:
        sender.close()
    cv2.destroyAllWindows()
    print('확정된 동작:', fired if fired else '없음')
    return fired


if __name__ == '__main__':
    main()
