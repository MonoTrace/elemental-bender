"""HaGRID 양손 자세(정지 사진) → 양손 21점 좌표 → MLP 분류. (방어 동작 후보 선정용)

이미지는 쓰지 않는다. HaGRID 라벨 파일에 MediaPipe로 찍힌 손 좌표(hand_landmarks)가 이미 들어 있다.
분할은 HaGRID 공식 train / val / test (사람 단위로 분리됨) 그대로 사용.

클래스: 양손 자세 7종 + NONE(양손이 보이지만 양손 자세가 아닌 사진: no_gesture, 한 손 동작 사진)

사용 예
  python train_twohand.py --root ~/Downloads/hagrid_ann/annotations --out ../data/twohand_results.json \
      --save-model ../data/twohand_mlp.keras
"""
import argparse
import json
from pathlib import Path
import numpy as np

ALL_TWO_HAND = ['hand_heart', 'hand_heart2', 'thumb_index2', 'timeout', 'holy', 'take_picture', 'xsign']
NONE_SOURCES = ['no_gesture', 'palm', 'fist', 'stop', 'peace', 'like', 'one']
TWO_HAND = list(ALL_TWO_HAND)          # --keep으로 바뀜. 안 쓰는 양손 자세는 NONE으로 묶임
CLASSES = TWO_HAND + ['NONE']


def hand_shape(h):
    """(21,2) → 손목 기준·손 크기로 나눈 42개 + 손목 위치, 손 크기."""
    wrist = h[0]
    size = max(np.linalg.norm(h[9] - h[0]), 1e-3)          # 손목→중지 뿌리
    return ((h - wrist) / size).reshape(-1), wrist, size


def twohand_features(hands):
    """hands: 손 2개의 (21,2) 좌표. 화면 왼쪽 손을 먼저 → 42 + 42 + 양손 관계 3 = 87개."""
    a, b = sorted([np.asarray(h, np.float32) for h in hands], key=lambda h: h[0, 0])
    sa, wa, za = hand_shape(a)
    sb, wb, zb = hand_shape(b)
    ref = (za + zb) / 2
    rel = (wb - wa) / ref                                     # 두 손목 사이 상대 위치 (손 크기 단위)
    return np.concatenate([sa, sb, rel, [zb / za]]).astype(np.float32)


def load_split(root, split, none_cap):
    X, y = [], []
    rng = np.random.default_rng(0)
    unused = [g for g in ALL_TWO_HAND if g not in TWO_HAND]
    for name in TWO_HAND + unused + NONE_SOURCES:
        path = Path(root) / split / f'{name}.json'
        if not path.exists():
            continue
        rows = [v['hand_landmarks'] for v in json.loads(path.read_text()).values()
                if len(v['hand_landmarks']) == 2 and all(len(h) == 21 for h in v['hand_landmarks'])]
        if name not in TWO_HAND:
            rng.shuffle(rows)
            rows = rows[:none_cap // len(NONE_SOURCES + unused)]
        label = CLASSES.index(name) if name in TWO_HAND else CLASSES.index('NONE')
        # 좌우 반전 사본도 추가: 방어 자세(X자·하트·프레임·엄지검지)는 좌우 대칭이라 의미가 안 바뀜.
        # 웹캠 화면이 HaGRID 사진과 좌우가 반대여도 인식되게 하기 위함 (Jester 쪽은 반전 금지)
        mirrored = [[[[1 - x, yy] for x, yy in h] for h in r] for r in rows]
        X += [twohand_features(r) for r in rows + mirrored]
        y += [label] * (2 * len(rows))
    return np.array(X), np.array(y)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--root', required=True, help='HaGRID annotations 폴더 (train/val/test 하위 폴더)')
    ap.add_argument('--out', required=True)
    ap.add_argument('--save-model')
    ap.add_argument('--keep', nargs='+', choices=ALL_TWO_HAND, help='남길 양손 자세. 나머지 양손 자세는 NONE')
    args = ap.parse_args()
    if args.keep:
        TWO_HAND[:] = args.keep
        CLASSES[:] = args.keep + ['NONE']

    import tensorflow as tf
    from sklearn.metrics import confusion_matrix, classification_report
    tf.keras.utils.set_random_seed(42)
    (Xtr, ytr), (Xva, yva), (Xte, yte) = (load_split(args.root, s, cap) for s, cap in
                                          (('train', 15000), ('val', 3000), ('test', 5000)))
    print('학습/멈춤판정/테스트:', len(ytr), len(yva), len(yte))
    print('클래스별 학습 수:', dict(zip(CLASSES, np.bincount(ytr, minlength=len(CLASSES)).tolist())))
    mean, std = Xtr.mean(0), Xtr.std(0) + 1e-6
    norm = lambda X: (X - mean) / std
    # kinivi 손모양 분류기(Dense 20 → 10)와 같은 뼈대, 입력이 두 배라 조금 키움
    model = tf.keras.Sequential([
        tf.keras.layers.Input(shape=(Xtr.shape[1],)),
        tf.keras.layers.Dropout(0.2),
        tf.keras.layers.Dense(64, activation='relu'),
        tf.keras.layers.Dropout(0.3),
        tf.keras.layers.Dense(32, activation='relu'),
        tf.keras.layers.Dense(len(CLASSES), activation='softmax')])
    model.compile(optimizer='adam', loss='sparse_categorical_crossentropy', metrics=['accuracy'])
    hist = model.fit(norm(Xtr), ytr, epochs=200, batch_size=256, validation_data=(norm(Xva), yva), verbose=0,
                     callbacks=[tf.keras.callbacks.EarlyStopping(patience=15, restore_best_weights=True)])
    pred = model.predict(norm(Xte), verbose=0).argmax(1)
    acc = float((pred == yte).mean())
    cm = confusion_matrix(yte, pred, labels=range(len(CLASSES)))
    print(f'\n테스트 정확도 {acc:.1%} (에폭 {len(hist.history["loss"])}, 파라미터 {model.count_params()})')
    print(classification_report(yte, pred, target_names=CLASSES, digits=3))
    print('혼동행렬 (행=정답, 열=예측):')
    for c, row in zip(CLASSES, cm.tolist()):
        print(f'  {c:13} {row}')
    report = classification_report(yte, pred, target_names=CLASSES, output_dict=True)
    Path(args.out).write_text(json.dumps(dict(
        classes=CLASSES, test_accuracy=round(acc, 4), params=int(model.count_params()),
        f1={c: round(report[c]['f1-score'], 3) for c in CLASSES}, confusion_matrix=cm.tolist()),
        ensure_ascii=False, indent=2), encoding='utf-8')
    if args.save_model:
        model.save(args.save_model)
        np.savez(Path(args.save_model).with_suffix('.norm.npz'), mean=mean, std=std, classes=np.array(CLASSES))
    print('저장:', args.out)


if __name__ == '__main__':
    main()
