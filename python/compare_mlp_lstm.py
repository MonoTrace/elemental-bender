"""같은 Jester 데이터·분할·전처리·학습 설정에서 모델만 바꿔 비교: LSTM vs MLP(16프레임을 펼쳐 한꺼번에 입력).

train_lstm.py와 같은 입력(전체 관절+이동량, 16×46), 같은 분할(학습 15%를 멈춤판정용, --val은 채점만),
같은 표준화·Dropout·Dense32·조기 종료를 쓰고, 가운데 층만 LSTM(64) ↔ Flatten+Dense(64)로 바꾼다.
결과: python/results/mlp_vs_lstm_seed{42,1,2}.json (3회 반복)

사용 예
  python compare_mlp_lstm.py --data ../data --seed 42 --out results/mlp_vs_lstm_seed42.json
"""
import argparse
import glob
import json
import os
import sys
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from train_lstm import load

KEEP = ['Swiping Right', 'Turning Hand Clockwise', 'Pulling Hand In', 'Swiping Down']


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--data', required=True, help='mini_train_*.npz, mini_val_*.npz가 있는 폴더')
    ap.add_argument('--seed', type=int, default=42, help='가중치 초기화 seed (데이터 분할은 42로 고정)')
    ap.add_argument('--out', required=True)
    args = ap.parse_args()

    import tensorflow as tf
    from sklearn.model_selection import train_test_split
    out = {}
    for task in ('4+NONE', '10class'):
        train = load(sorted(glob.glob(os.path.join(args.data, 'mini_train_*.npz'))))
        test = load(sorted(glob.glob(os.path.join(args.data, 'mini_val_*.npz'))))
        classes = list(train['classes'])
        if task == '4+NONE':
            new = KEEP + ['NONE']
            remap = np.array([new.index(c) if c in KEEP else 4 for c in classes])
            for d in (train, test):
                d['y'] = remap[d['y']]
            classes = new
        idx_tr, idx_stop = train_test_split(np.arange(len(train['y'])), test_size=0.15,
                                            stratify=train['y'], random_state=42)
        Xtr, ytr = train['X_full'][idx_tr], train['y'][idx_tr]
        mean, std = Xtr.reshape(-1, 46).mean(0), Xtr.reshape(-1, 46).std(0) + 1e-6
        n = lambda X: (X - mean) / std
        Xs, ys, Xte, yte = n(train['X_full'][idx_stop]), train['y'][idx_stop], n(test['X_full']), test['y']
        counts = np.bincount(ytr, minlength=len(classes))
        cw = {i: len(ytr) / (len(classes) * c) for i, c in enumerate(counts)} if task == '4+NONE' else None
        for name in ('LSTM', 'MLP'):
            tf.keras.utils.set_random_seed(args.seed)
            body = ([tf.keras.layers.LSTM(64)] if name == 'LSTM'
                    else [tf.keras.layers.Flatten(), tf.keras.layers.Dense(64, activation='relu')])
            m = tf.keras.Sequential([tf.keras.layers.Input((16, 46)), tf.keras.layers.Dropout(0.2), *body,
                                     tf.keras.layers.Dropout(0.5), tf.keras.layers.Dense(32, activation='relu'),
                                     tf.keras.layers.Dense(len(classes), activation='softmax')])
            m.compile(optimizer='adam', loss='sparse_categorical_crossentropy', metrics=['accuracy'])
            h = m.fit(n(Xtr), ytr, epochs=300, batch_size=64, validation_data=(Xs, ys), verbose=0, class_weight=cw,
                      callbacks=[tf.keras.callbacks.EarlyStopping(patience=25, restore_best_weights=True)])
            p = m.predict(Xte, verbose=0).argmax(1)
            acc = float((p == yte).mean())
            rec = [round(float((p[yte == i] == i).mean()), 3) for i in range(len(classes))]
            out[f'{task} {name}'] = dict(acc=round(acc, 4), params=int(m.count_params()),
                                         epochs=len(h.history['loss']), recall=rec)
            print(task, name, f'{acc:.1%}', 'params', m.count_params(), 'recall', rec, flush=True)
    with open(args.out, 'w', encoding='utf-8') as f:
        json.dump(dict(classes4=KEEP + ['NONE'], seed=args.seed, results=out), f, ensure_ascii=False, indent=2)
    print('저장:', args.out)


if __name__ == '__main__':
    main()
