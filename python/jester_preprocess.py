"""Jester 영상(JPG 프레임 폴더) → MediaPipe 손 관절 → 정규화 → 16프레임 시퀀스(npz).

전처리 단계
 1) 프레임 읽기: 12fps, 높이 100px JPG. MediaPipe가 작은 손을 놓치므로 --scale 배 확대한다.
 2) 손 관절 추출: Hand Landmarker(VIDEO 모드, 손 1개)로 프레임마다 21점 (x, y) 좌표.
 3) 누락 처리: 손이 안 잡힌 프레임은 mask=0, 직전 값으로 채운다(앞쪽은 처음 검출값).
 4) 길이 통일: 영상 길이(보통 30~37프레임)를 16프레임으로 균등 샘플링.
 5) 특징 두 가지 생성 (비교 실험용)
    A. tip   : 검지 끝(8번) 위치의 첫 프레임 대비 이동량         → (16, 2)   kinivi point_history 방식
    B. full  : 손목 기준·손 크기로 나눈 21관절(42) + 손목 이동량(2) + 손목 속도(2) → (16, 46)
 6) 저장: X_tip, X_full, mask, y(클래스 번호), video_id, 검출률 통계.

사용 예
  ../.venv/bin/python jester_preprocess.py --root ~/Downloads/jester_sample --csv ~/Downloads/jester_sample/sample.csv \
      --frames-dir Train --out ../data/jester_sample.npz --vis ../data/vis --scale 1 3
"""
import argparse
import csv
import json
from pathlib import Path
import numpy as np

CLASSES = ['Swiping Left', 'Swiping Right', 'Turning Hand Clockwise', 'Turning Hand Counterclockwise',
           'Pushing Hand Away', 'Pulling Hand In', 'Swiping Up', 'Swiping Down', 'No gesture', 'Doing other things']
# 게임 명령으로의 매핑 (No gesture / Doing other things → NONE)
GAME = ['FIRE_ATTACK', 'FIRE_DEFEND', 'WATER_ATTACK', 'WATER_DEFEND', 'AIR_ATTACK', 'AIR_DEFEND',
        'EARTH_ATTACK', 'EARTH_DEFEND', 'NONE', 'NONE']
SEQ = 16
CONNECTIONS = [(0,1),(1,2),(2,3),(3,4),(0,5),(5,6),(6,7),(7,8),(5,9),(9,10),(10,11),(11,12),
               (9,13),(13,14),(14,15),(15,16),(13,17),(17,18),(18,19),(19,20),(0,17)]


def make_detector(model_path):
    import mediapipe as mp
    options = mp.tasks.vision.HandLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_path=str(model_path)),
        running_mode=mp.tasks.vision.RunningMode.VIDEO, num_hands=1,
        min_hand_detection_confidence=0.3, min_hand_presence_confidence=0.3, min_tracking_confidence=0.3)
    return mp.tasks.vision.HandLandmarker.create_from_options(options)


def extract(detector, frame_paths, scale):
    """프레임마다 21점 (x, y) [0~1 정규화 좌표]와 검출 여부. 확대한 영상에서 추출."""
    import cv2
    import mediapipe as mp
    points, mask = [], []
    for i, path in enumerate(frame_paths):
        image = cv2.imread(str(path))
        if scale != 1:
            image = cv2.resize(image, None, fx=scale, fy=scale, interpolation=cv2.INTER_CUBIC)
        rgb = cv2.cvtColor(image, cv2.COLOR_BGR2RGB)
        # Jester는 12fps → 프레임 간 83ms. VIDEO 모드는 증가하는 timestamp가 필요하다.
        result = detector.detect_for_video(mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb), int(i * 1000 / 12))
        if result.hand_landmarks:
            points.append([[p.x, p.y] for p in result.hand_landmarks[0]])
            mask.append(1)
        else:
            points.append(None)
            mask.append(0)
    return points, np.array(mask, dtype=np.float32)


def fill_missing(points):
    """누락 프레임을 직전 검출값으로 채운다. 하나도 없으면 None."""
    first = next((p for p in points if p is not None), None)
    if first is None:
        return None
    out, last = [], first
    for p in points:
        last = p if p is not None else last
        out.append(last)
    return np.array(out, dtype=np.float32)  # (T, 21, 2)


def resample(array, n=SEQ):
    """길이 T → n 균등 샘플링 (가장 가까운 프레임 선택)."""
    index = np.linspace(0, len(array) - 1, n).round().astype(int)
    return array[index]


def features(seq, aspect):
    """seq: (16, 21, 2) 화면 좌표. x에 가로/세로 비율을 곱해 실제 비율로 맞춘다."""
    seq = seq.copy()
    seq[..., 0] *= aspect
    wrist = seq[:, 0:1, :]                                      # (16,1,2)
    size = np.linalg.norm(seq[:, 9] - seq[:, 0], axis=1)         # 손목→중지 뿌리 거리 = 손 크기
    size = np.maximum(size, 1e-3)[:, None, None]
    shape = ((seq - wrist) / size).reshape(SEQ, 42)              # 손 모양: 위치·크기와 무관
    ref = size.mean()
    move = (seq[:, 0] - seq[0, 0]) / ref                         # 손목이 처음 위치에서 얼마나 이동했나
    vel = np.vstack([np.zeros((1, 2)), np.diff(seq[:, 0], axis=0)]) / ref  # 프레임 간 이동량
    full = np.concatenate([shape, move, vel], axis=1)            # (16, 46)
    tip = (seq[:, 8] - seq[0, 8]) / ref                          # 검지 끝 이동 (16, 2)
    return tip.astype(np.float32), full.astype(np.float32)


def draw(frame_path, pts, scale):
    import cv2
    image = cv2.imread(str(frame_path))
    image = cv2.resize(image, None, fx=3, fy=3, interpolation=cv2.INTER_CUBIC)
    if pts is not None:
        h, w = image.shape[:2]
        xy = [(int(x * w), int(y * h)) for x, y in pts]
        for a, b in CONNECTIONS:
            cv2.line(image, xy[a], xy[b], (255, 255, 255), 1)
        for p in xy:
            cv2.circle(image, p, 3, (0, 220, 120), -1)
    return image


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--root', required=True, help='Jester 폴더 (프레임 폴더의 상위)')
    ap.add_argument('--csv', required=True, help='video_id,label 열을 가진 라벨 CSV')
    ap.add_argument('--frames-dir', default='', help='root 아래 영상 폴더가 있는 하위 경로 (예: Train)')
    ap.add_argument('--out', required=True)
    ap.add_argument('--vis', help='시각화 이미지를 저장할 폴더')
    ap.add_argument('--scale', type=float, nargs='+', default=[3], help='확대 배율. 여러 개 주면 검출률 비교, 마지막 값으로 저장')
    ap.add_argument('--limit', type=int, default=0)
    ap.add_argument('--shard', default='0/1', help='병렬 실행용 분할 k/n: n개 프로세스 중 k번째 몫만 처리')
    args = ap.parse_args()

    import cv2
    model = Path(__file__).resolve().parent / 'models' / 'hand_landmarker.task'
    root = Path(args.root).expanduser() / args.frames_dir
    rows = [r for r in csv.DictReader(open(Path(args.csv).expanduser(), encoding='utf-8')) if r['label'] in CLASSES]
    if args.limit:
        rows = rows[:args.limit]
    k, n = map(int, args.shard.split('/'))
    rows = rows[k::n]

    stats = {}
    for scale in args.scale:
        X_tip, X_full, masks, ys, ids, per_class = [], [], [], [], [], {}
        for row in rows:
            frames = sorted((root / row['video_id']).glob('*.jpg'))
            if not frames:
                continue
            with make_detector(model) as detector:   # 영상마다 새로 만들어 추적 상태를 초기화
                points, mask = extract(detector, frames, scale)
            c = per_class.setdefault(row['label'], [0, 0, 0])
            c[0] += int(mask.sum()); c[1] += len(mask); c[2] += 1
            filled = fill_missing(points)
            if filled is None:
                continue                              # 손을 한 번도 못 찾은 영상은 제외
            h, w = cv2.imread(str(frames[0])).shape[:2]
            tip, full = features(resample(filled), w / h)
            X_tip.append(tip); X_full.append(full); masks.append(resample(mask))
            ys.append(CLASSES.index(row['label'])); ids.append(int(row['video_id']))
            if args.vis and scale == args.scale[-1] and row['video_id'] not in {str(i) for i in ids[:-1]}:
                vis = Path(args.vis); vis.mkdir(parents=True, exist_ok=True)
                pick = np.linspace(0, len(frames) - 1, 6).round().astype(int)
                strip = np.hstack([draw(frames[i], points[i], scale) for i in pick])
                cv2.putText(strip, row['label'], (8, 22), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (0, 255, 255), 2)
                cv2.imwrite(str(vis / f"{row['label'].replace(' ', '_')}_{row['video_id']}.jpg"), strip)
        total = sum(v[0] for v in per_class.values()), sum(v[1] for v in per_class.values())
        stats[f'x{scale:g}'] = dict(
            frame_detection_rate=round(total[0] / max(total[1], 1), 3),
            videos_used=len(ys), videos_total=sum(v[2] for v in per_class.values()),
            per_class={k: round(v[0] / max(v[1], 1), 3) for k, v in per_class.items()})
        print(f'scale x{scale:g}: 프레임 검출률 {stats[f"x{scale:g}"]["frame_detection_rate"]:.1%}, '
              f'사용 가능 영상 {len(ys)}/{stats[f"x{scale:g}"]["videos_total"]}', flush=True)

    out = Path(args.out); out.parent.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(out, X_tip=np.array(X_tip), X_full=np.array(X_full), mask=np.array(masks),
                        y=np.array(ys), video_id=np.array(ids), classes=np.array(CLASSES), game=np.array(GAME))
    out.with_suffix('.stats.json').write_text(json.dumps(stats, ensure_ascii=False, indent=2), encoding='utf-8')
    print(f'저장: {out}  X_tip {np.array(X_tip).shape}  X_full {np.array(X_full).shape}')


if __name__ == '__main__':
    main()
