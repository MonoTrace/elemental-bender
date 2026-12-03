"""공격(한 손 움직임, Jester LSTM) + 방어(양손 자세, HaGRID MLP) 실시간 인식 → 화면 표시 / UDP.

  손 1개가 보이면 → 공격 LSTM: 최근 16프레임(12fps, 약 1.3초) 움직임을 보고 판단
  손 2개가 보이면 → 방어 MLP : 매 프레임 양손 자세를 보고 판단
  손 0개          → 아무것도 안 함

확정 규칙 (오발동 방지)
  공격: 확률 --attack-threshold 이상이 --attack-confirm 프레임 연속
  방어: 확률 --defense-threshold 이상이 --defense-confirm 프레임 연속 (자세를 잠깐 유지)
  둘 다: 한 번 확정되면 --cooldown 초 동안 새 확정 없음

동작 ↔ 원소 (팀원과 바꾸려면 아래 ATTACK_MAP / DEFENSE_MAP만 수정)

사용 예
  python realtime_combat.py                 # 웹캠, 화면 표시
  python realtime_combat.py --udp           # + Unity 전송 (영상은 http://127.0.0.1:5056/frame.jpg)
  python realtime_combat.py --frames ~/Downloads/jester/mini/20bn-jester-v1/145175 --no-preview   # 웹캠 없이 시험
"""
import argparse
import queue
import threading
import time
import traceback
from collections import deque
from pathlib import Path

import numpy as np

from jester_preprocess import SEQ, features
from train_twohand import twohand_features
from realtime_lstm import frame_source, JESTER_FPS

HERE = Path(__file__).resolve().parent
DATA = HERE / 'trained'                 # 학습된 공격 LSTM / 방어 MLP (+ .norm.npz)
LANDMARKER = HERE / 'models' / 'hand_landmarker.task'
LANDMARKER_URL = ('https://storage.googleapis.com/mediapipe-models/hand_landmarker/'
                  'hand_landmarker/float16/1/hand_landmarker.task')


def ensure_landmarker():
    """app.py와 같은 방식: MediaPipe 손 모델이 없으면 처음 한 번 내려받음 (models/는 .gitignore 대상)."""
    if not LANDMARKER.exists():
        import urllib.request
        LANDMARKER.parent.mkdir(parents=True, exist_ok=True)
        print('Downloading official Hand Landmarker model...')
        tmp = LANDMARKER.with_suffix('.download')
        urllib.request.urlretrieve(LANDMARKER_URL, tmp)
        tmp.replace(LANDMARKER)
    return LANDMARKER

ATTACK_MAP = {'Swiping Right': 'FIRE', 'Turning Hand Clockwise': 'WATER',
              'Pulling Hand In': 'AIR', 'Swiping Down': 'EARTH'}
DEFENSE_MAP = {'xsign': 'FIRE', 'hand_heart': 'WATER', 'take_picture': 'AIR', 'thumb_index2': 'EARTH'}
# 동작별 (확신 기준, 연속 프레임 수). 없으면 --attack-threshold / --attack-confirm.
# 웹캠 테스트(2026-12-02): 물(시계 돌리기)은 계속 1등으로 맞게 보지만 확신이 0.45~0.65에 머묾
#   → 확신 대신 '0.7초(8프레임) 꾸준히 1등'이면 발동
ATTACK_RULE_OVERRIDE = {'Turning Hand Clockwise': (0.45, 8),
                        'Pulling Hand In': (0.7, 3), 'Swiping Down': (0.7, 3)}   # 웹캠에서 0.5~0.8에 자주 머묾


def load(model_path):
    import tensorflow as tf
    norm = np.load(Path(model_path).with_suffix('.norm.npz'))
    return tf.keras.models.load_model(model_path), norm['mean'], norm['std'], [str(c) for c in norm['classes']]


class Combat:
    def __init__(self, args):
        self.atk, self.atk_mean, self.atk_std, self.atk_classes = load(args.attack_model)
        self.dfn, self.dfn_mean, self.dfn_std, self.dfn_classes = load(args.defense_model)
        self.args = args
        self.buffer = deque(maxlen=SEQ)
        self.streak = {'ATTACK': (None, 0), 'DEFEND': (None, 0)}
        self.last_fire = -1e9
        self.defense_armed = True              # 방어는 자세를 풀었다가 다시 잡아야 다음 발동
        self.status = ''                       # 화면/로그용: 지금 모델이 보는 것

    def _confirm(self, kind, name, prob, threshold, need):
        """같은 판정이 need번 연속이면 True."""
        prev, n = self.streak[kind]
        if name is None or name == 'NONE' or prob < threshold:
            self.streak[kind] = (None, 0)
            return False
        n = n + 1 if name == prev else 1
        self.streak[kind] = (name, n)
        return n >= need

    def update(self, t, hands, aspect):
        """hands: 손마다 (21,2) 정규화 좌표 리스트. 확정되면 dict(action, element, gesture, confidence) 반환."""
        a = self.args
        cooling = t - self.last_fire < a.cooldown
        if len(hands) >= 2:                                   # ── 방어: 양손 자세
            self.buffer.append(None)                          # 양손일 땐 공격 버퍼에 '손 없음'으로 기록
            self.streak['ATTACK'] = (None, 0)
            x = ((twohand_features(hands[:2]) - self.dfn_mean) / self.dfn_std)[None].astype(np.float32)
            p = self.dfn(x, training=False).numpy()[0]
            k = int(p.argmax()); name = self.dfn_classes[k]
            self.status = f'2 hands: {name} {p[k]:.2f}' + ('' if self.defense_armed else ' (release to re-arm)')
            if name == 'NONE' and p[k] >= 0.5:
                self.defense_armed = True                     # 방어 자세를 풀었음
            if (self._confirm('DEFEND', name, p[k], a.defense_threshold, a.defense_confirm)
                    and not cooling and self.defense_armed):
                self.defense_armed = False
                return self._fire(t, 'DEFEND', DEFENSE_MAP[name], name, p[k])
            return None
        self.defense_armed = True                             # 손을 하나 내리면 방어 재무장
        self.streak['DEFEND'] = (None, 0)
        self.buffer.append(np.asarray(hands[0], np.float32) if hands else None)
        if len(self.buffer) < SEQ or sum(h is not None for h in self.buffer) < SEQ // 2:
            self.status = f'{len(hands)} hand: (collecting)'
            self.streak['ATTACK'] = (None, 0)
            return None
        seq, last = [], None                                  # ── 공격: 한 손 움직임
        first = next(h for h in self.buffer if h is not None)
        for h in self.buffer:                                 # 누락은 직전 값(앞쪽은 첫 검출값)으로 채움
            last = h if h is not None else (last if last is not None else first)
            seq.append(last)
        _, full = features(np.array(seq), aspect)
        x = ((full - self.atk_mean) / self.atk_std)[None].astype(np.float32)
        p = self.atk(x, training=False).numpy()[0]
        k = int(p.argmax()); name = self.atk_classes[k]
        self.status = f'1 hand: {name} {p[k]:.2f}'
        threshold, need = ATTACK_RULE_OVERRIDE.get(name, (a.attack_threshold, a.attack_confirm))
        if self._confirm('ATTACK', name, p[k], threshold, need) and not cooling:
            self.buffer.clear()                               # 같은 동작이 연달아 두 번 잡히지 않게
            return self._fire(t, 'ATTACK', ATTACK_MAP[name], name, p[k])
        return None

    def _fire(self, t, action, element, gesture, prob):
        self.last_fire = t
        self.streak = {'ATTACK': (None, 0), 'DEFEND': (None, 0)}
        return dict(action=action, element=element, gesture=gesture, confidence=round(float(prob), 3))


def make_detector(model_path):
    import mediapipe as mp
    options = mp.tasks.vision.HandLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_path=str(model_path)),
        running_mode=mp.tasks.vision.RunningMode.VIDEO, num_hands=2,
        min_hand_detection_confidence=0.5, min_hand_presence_confidence=0.5, min_tracking_confidence=0.5)
    return mp.tasks.vision.HandLandmarker.create_from_options(options)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--attack-model', default=str(DATA / 'attack_lstm.keras'))
    ap.add_argument('--defense-model', default=str(DATA / 'defense_mlp.keras'))
    ap.add_argument('--camera', type=int, default=0)
    ap.add_argument('--video', help='웹캠 대신 녹화 영상')
    ap.add_argument('--frames', help='Jester 프레임 폴더 (시험용)')
    ap.add_argument('--scale', type=float, default=2)
    ap.add_argument('--attack-threshold', type=float, default=0.8)
    ap.add_argument('--attack-confirm', type=int, default=3)
    ap.add_argument('--defense-threshold', type=float, default=0.8)
    ap.add_argument('--defense-confirm', type=int, default=4, help='12fps 기준 4프레임 ≈ 0.33초 유지')
    ap.add_argument('--cooldown', type=float, default=1.2)
    ap.add_argument('--udp', action='store_true', help='Unity로 전송 (127.0.0.1:5055)')
    ap.add_argument('--no-preview', action='store_true', help='OpenCV 창 끄기 (Unity 영상 전송은 유지)')
    ap.add_argument('--preview-port', type=int, default=5056)
    ap.add_argument('--no-unity-preview', action='store_true', help='Unity로 영상 JPEG 전송 끄기')
    args = ap.parse_args()

    import cv2
    import mediapipe as mp
    combat = Combat(args)
    sender = None
    if args.udp:
        from transport import Sender
        sender = Sender()
    stream = None
    if not args.no_unity_preview:
        from preview_stream import PreviewStream
        try:
            stream = PreviewStream(args.preview_port)
            print(f'Unity preview: http://127.0.0.1:{args.preview_port}/frame.jpg', flush=True)
        except OSError as error:
            print(f'Unity preview unavailable: {error}. Recognition remains active.', flush=True)
    events = []
    # 인식 결과: 인식 스레드가 쓰고, 화면 루프가 읽는다 (값 통째 교체라 잠금 불필요).
    state = {'hands': [], 'shown': '', 'shown_until': 0.0, 'failed': False}
    jobs = queue.Queue()

    def recognize(detector):
        """keep 프레임(12fps, Jester 학습 속도)만 받아 손 인식·LSTM/MLP 판정·UDP 전송."""
        last_log, last_ms, last_published = -1, -1, 0
        try:
            while (job := jobs.get()) is not None:
                t, frame = job
                last_ms = max(int(t * 1000), last_ms + 1)   # MediaPipe VIDEO 모드는 ms 시각이 반드시 증가해야 함
                rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
                res = detector.detect_for_video(mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb), last_ms)
                hands = [np.array([[p.x, p.y] for p in h], np.float32) for h in res.hand_landmarks]
                state['hands'] = hands
                ev = combat.update(t, hands, frame.shape[1] / frame.shape[0])
                if ev:
                    events.append((round(t, 2), ev['action'], ev['element'], ev['gesture']))
                    print(f'{t:7.2f}s  ★ {ev["element"]} {ev["action"]:6}  ({ev["gesture"]}, {ev["confidence"]:.2f})', flush=True)
                    state['shown'], state['shown_until'] = f'{ev["element"]} {ev["action"]}', t + 1.0
                if sender:
                    if ev:
                        sender.send(ev['element'], len(hands), action=ev['action'], gesture=ev['gesture'],
                                    confidence=ev['confidence'])
                    else:
                        sender.send('NONE', len(hands))
                if t - last_log >= 1:
                    fps = ''
                    if stream and last_log >= 0:
                        fps = f'   | Unity 영상 {(stream.published - last_published) / (t - last_log):.0f}fps'
                    last_published = stream.published if stream else 0
                    print(f'{t:7.2f}s  {combat.status}{fps}', flush=True)
                    last_log = t
        except Exception:
            traceback.print_exc()
            state['failed'] = True

    with make_detector(ensure_landmarker()) as detector:
        # 인식은 별도 스레드에서 12fps로, 화면(Unity 미리보기)은 카메라 속도(최대 30fps) 그대로.
        # 같은 스레드에서 하면 인식하는 동안 카메라 프레임을 놓쳐 미리보기가 ~17fps로 떨어진다.
        worker = threading.Thread(target=recognize, args=(detector,), daemon=True)
        worker.start()
        try:
            for t, frame, keep in frame_source(args, all_frames=True):
                if state['failed']:
                    raise RuntimeError('손 인식 스레드가 중단되었습니다. 위 오류를 확인하세요.')
                if keep:
                    jobs.put((t, frame))
                hands, shown, shown_until = state['hands'], state['shown'], state['shown_until']
                if stream or not args.no_preview:
                    view = frame.copy()
                    for h in hands:
                        for x, y in h:
                            cv2.circle(view, (int(x * view.shape[1]), int(y * view.shape[0])), 3, (0, 255, 180), -1)
                    if not args.frames and not args.video:
                        view = cv2.flip(view, 1)                  # 거울 표시 (인식 좌표는 원본)
                    cv2.putText(view, shown if t < shown_until else '-', (20, 40), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (0, 255, 255), 2)
                    cv2.putText(view, combat.status, (20, 75), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 1)
                    guide = ['ATTACK (1 hand): FIRE swipe right | WATER twist hand clockwise | AIR pull open hand toward chest | EARTH swipe down',
                             'DEFEND (2 hands, hold): FIRE X-sign | WATER heart | AIR photo frame | EARTH thumb-index']
                    for i, line in enumerate(guide):
                        y = view.shape[0] - 40 + i * 22
                        cv2.putText(view, line, (12, y), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (0, 0, 0), 3)
                        cv2.putText(view, line, (12, y), cv2.FONT_HERSHEY_SIMPLEX, 0.5, (255, 255, 255), 1)
                    if stream:
                        stream.publish(view)               # Unity RawImage용 (거울 표시 + 손 좌표 오버레이)
                if not args.no_preview:
                    cv2.imshow('ELEMENTAL BENDER - attack/defense (Q: quit)', view)
                    if cv2.waitKey(1) & 0xff == ord('q'):
                        break
        finally:
            jobs.put(None)                     # 남은 keep 프레임까지 처리한 뒤 종료
            worker.join()
    if sender:
        sender.close()
    if stream:
        stream.close()
    cv2.destroyAllWindows()
    print('확정된 이벤트:', events if events else '없음')
    return events


if __name__ == '__main__':
    main()
