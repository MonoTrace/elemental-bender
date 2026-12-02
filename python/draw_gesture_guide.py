"""8개 동작 안내 그림 → docs/gesture_guide.png

※ 재생성하려면 data/mini_train_*.npz(Jester 전처리 결과)와 HaGRID 라벨 파일이 필요 (저장소에는 없음)

실제 학습 데이터의 손 좌표로 그린다 (사진·영상은 쓰지 않음).
  공격: Jester npz의 16프레임 손 관절 (옅은색 → 진한색 = 시간 순서, 화살표 = 손목 이동 경로)
  방어: HaGRID 라벨 파일의 양손 21점
모두 '내가 거울 화면을 볼 때' 기준으로 좌우 반전해서 그림.
"""
import glob
import json
import os
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from jester_preprocess import CONNECTIONS

ROOT = Path(__file__).resolve().parent.parent
FONT = '/System/Library/Fonts/AppleSDGothicNeo.ttc'
W, H = 360, 400
ATTACK = [('Swiping Right', '불 공격', '손 펴고 내 왼쪽 → 오른쪽으로 휘두르기'),
          ('Turning Hand Clockwise', '물 공격', '손목 축으로 손을 비틀기 (손가락 옆→위)'),
          ('Pulling Hand In', '공기 공격', '편 손을 카메라 앞에서 가슴 쪽으로 당기기'),
          ('Swiping Down', '흙 공격', '손을 위에서 아래로 쓸어내리기')]
DEFENSE = [('xsign', '불 방어', '두 팔을 가슴 앞에서 X자로 교차'), ('hand_heart', '물 방어', '양손으로 큰 하트'),
           ('take_picture', '공기 방어', '양손 엄지·검지로 사각 프레임'), ('thumb_index2', '흙 방어', '양손 모두 엄지·검지 펴기')]


def draw_hand(d, pts, color, width=3, dot=4):
    for a, b in CONNECTIONS:
        d.line([tuple(pts[a]), tuple(pts[b])], fill=color, width=width)
    for x, y in pts:
        d.ellipse([x - dot, y - dot, x + dot, y + dot], fill=color)


def panel(title, sub, font_b, font_s):
    img = Image.new('RGB', (W, H), (250, 250, 250))
    d = ImageDraw.Draw(img)
    d.rectangle([0, 0, W - 1, H - 1], outline=(200, 200, 200))
    d.text((16, 12), title, fill=(20, 20, 20), font=font_b)
    d.text((16, 48), sub, fill=(90, 90, 90), font=font_s)
    return img, d


def attack_panels(font_b, font_s):
    X, Y, M = [], [], []
    for f in sorted(glob.glob(str(ROOT / 'data' / 'mini_train_*.npz'))):
        z = np.load(f)
        X.append(z['X_full']); Y.append(z['y']); M.append(z['mask'])
        classes = [str(c) for c in z['classes']]
    X, Y, M = np.concatenate(X), np.concatenate(Y), np.concatenate(M)
    out = []
    for name, title, sub in ATTACK:
        idx = np.where((Y == classes.index(name)) & (M.sum(1) >= 13))[0]
        med = np.median(X[idx][:, :, 42:44], axis=0)                 # 손목 이동의 대표 경로
        if 'Turning' in name:
            mv = X[idx][:, :, 42:44]
            path = np.linalg.norm(np.diff(mv, axis=1), axis=2).sum(1)
            net = np.linalg.norm(mv[:, -1] - mv[:, 0], axis=1)
            k = idx[np.argmax(path / (1 + 2 * net))]
        else:
            k = idx[np.argmin(((X[idx][:, :, 42:44] - med) ** 2).sum((1, 2)))]
        seq = X[k]
        pts = seq[:, :42].reshape(16, 21, 2) + seq[:, None, 42:44]   # 손 모양 + 손목 이동 (손 크기 단위)
        pts[..., 0] *= -1                                            # 거울 화면 기준
        lo, hi = pts.reshape(-1, 2).min(0), pts.reshape(-1, 2).max(0)
        s = min((W - 60) / (hi - lo)[0], (H - 130) / (hi - lo)[1])
        px = (pts - lo) * s + [30 + ((W - 60) - (hi - lo)[0] * s) / 2, 100]
        img, d = panel(title, sub, font_b, font_s)
        for t, c in ((0, (190, 200, 255)), (8, (120, 140, 245)), (15, (30, 50, 220))):   # 시작·중간·끝
            draw_hand(d, px[t], c, width=2, dot=3)
        wrist = px[:, 0]
        d.line([tuple(p) for p in wrist], fill=(230, 60, 40), width=4)
        e, p = wrist[-1], wrist[-2]
        v = (e - p) / (np.linalg.norm(e - p) + 1e-6)
        n = np.array([-v[1], v[0]])
        d.polygon([tuple(e + v * 14), tuple(e - v * 4 + n * 9), tuple(e - v * 4 - n * 9)], fill=(230, 60, 40))
        out.append(img)
    return out


def defense_panels(font_b, font_s):
    base = Path(os.path.expanduser('~/Downloads/hagrid_ann/annotations/test'))
    out = []
    for name, title, sub in DEFENSE:
        rows = [v['hand_landmarks'] for v in json.loads((base / f'{name}.json').read_text()).values()
                if len(v['hand_landmarks']) == 2 and all(len(h) == 21 for h in v['hand_landmarks'])]
        arr = np.array(rows, np.float32)                             # (N, 2, 21, 2)
        cen = arr - arr.reshape(len(arr), -1, 2).mean(1)[:, None, None]
        med = np.median(cen, 0)
        hands = cen[np.argmin(((cen - med) ** 2).sum((1, 2, 3)))].copy()   # 가장 대표적인 한 장
        hands[..., 0] *= -1
        allp = hands.reshape(-1, 2)
        lo, hi = allp.min(0), allp.max(0)
        s = min((W - 80) / (hi - lo)[0], (H - 140) / (hi - lo)[1])
        img, d = panel(title, sub, font_b, font_s)
        for h, color in zip(hands, [(40, 110, 230), (230, 120, 30)]):
            draw_hand(d, (h - lo) * s + [40 + ((W - 80) - (hi - lo)[0] * s) / 2, 110], color)
        out.append(img)
    return out


def main():
    font_t = ImageFont.truetype(FONT, 30, index=1)
    font_b = ImageFont.truetype(FONT, 26, index=1)
    font_s = ImageFont.truetype(FONT, 18)
    rows = [attack_panels(font_b, font_s), defense_panels(font_b, font_s)]
    canvas = Image.new('RGB', (W * 4 + 50, H * 2 + 170), 'white')
    d = ImageDraw.Draw(canvas)
    d.text((25, 18), '공격 = 한 손 움직임 (1~1.5초)   ·   옅은색 → 진한색 = 시간 순서, 빨간 화살표 = 손목 경로',
           fill=(20, 20, 20), font=font_s)
    d.text((25, 52 + H + 22), '방어 = 양손 자세 (0.5초 유지)   ·   파랑/주황 = 두 손',
           fill=(20, 20, 20), font=font_s)
    for r, row in enumerate(rows):
        for c, img in enumerate(row):
            canvas.paste(img, (25 + c * (W + 0), 52 + r * (H + 60)))
    d.text((25, canvas.height - 34), '내가 거울 화면을 볼 때 기준 · 실제 학습 데이터(Jester, HaGRID)의 손 관절 좌표로 그림',
           fill=(120, 120, 120), font=font_s)
    out = ROOT / 'docs' / 'gesture_guide.png'
    canvas.save(out)
    print('저장:', out)


if __name__ == '__main__':
    main()
