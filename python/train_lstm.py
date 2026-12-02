"""전처리된 Jester 시퀀스(npz)로 LSTM 학습 → 검증 정확도·혼동행렬, 특징 A(tip) vs B(full) 비교.

모델 구조는 kinivi LSTM과 같은 뼈대(Dropout → LSTM → Dropout → Dense → Softmax)에
입력 크기와 클래스 수만 바꾸고, 특징이 많아진 만큼 LSTM 크기를 키웠다.

사용 예 (TensorFlow가 설치된 환경에서)
  python train_lstm.py --train ../data/mini_train_*.npz --val ../data/mini_val_*.npz --out ../data/lstm_results.json
"""
import argparse
import json
from pathlib import Path
import numpy as np


def load(paths):
    parts = [np.load(p) for p in paths]
    out = {k: np.concatenate([p[k] for p in parts]) for k in ('X_tip', 'X_full', 'y')}
    out['classes'] = [str(c) for c in parts[0]['classes']]
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--train', nargs='+', required=True)
    ap.add_argument('--val', nargs='+', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--save-model', help='full 특징 LSTM 모델 저장 경로 (.keras)')
    ap.add_argument('--holdout', type=float, default=0.15,
                    help='학습 데이터에서 early stopping용으로 떼어낼 비율. 0이면 예전 방식(--val로 멈춤+채점)')
    ap.add_argument('--keep', nargs='+', help='남길 Jester 동작 이름들. 나머지는 NONE으로 묶음')
    args = ap.parse_args()

    import tensorflow as tf
    from sklearn.metrics import confusion_matrix, classification_report
    from sklearn.model_selection import train_test_split
    tf.keras.utils.set_random_seed(42)
    train, test = load(args.train), load(args.val)
    classes = train['classes']
    if args.keep:
        # 쓸 동작만 남기고 나머지(안 쓰는 동작, 무동작, 다른 행동)는 모두 NONE으로 묶는다
        new = args.keep + ['NONE']
        remap = np.array([new.index(c) if c in args.keep else len(args.keep) for c in classes])
        for d in (train, test):
            d['y'] = remap[d['y']]
        classes = new
        print('남긴 동작:', args.keep, '→ 나머지는 NONE')
    # --val 파일은 최종 채점(test)에만 쓴다. 멈출 시점은 학습 데이터 일부(stop)로 정한다.
    if args.holdout > 0:
        idx_tr, idx_stop = train_test_split(np.arange(len(train['y'])), test_size=args.holdout,
                                            stratify=train['y'], random_state=42)
    else:
        idx_tr, idx_stop = np.arange(len(train['y'])), None
    print(f'학습 {len(idx_tr)}개 / 멈춤판정 {0 if idx_stop is None else len(idx_stop)}개 / 채점 {len(test["y"])}개')
    print('클래스별 학습 수:', np.bincount(train['y'][idx_tr], minlength=len(classes)).tolist())

    results = {}
    for feat, units in (('X_tip', 16), ('X_full', 64)):
        Xtr, Xva = train[feat][idx_tr], test[feat]
        ytr = train['y'][idx_tr]
        # 학습 데이터의 평균·표준편차로 표준화 (채점 데이터 정보는 쓰지 않음)
        mean, std = Xtr.reshape(-1, Xtr.shape[-1]).mean(0), Xtr.reshape(-1, Xtr.shape[-1]).std(0) + 1e-6
        Xtr, Xva = (Xtr - mean) / std, (Xva - mean) / std
        if idx_stop is None:
            stop_data = (Xva, test['y'])
        else:
            stop_data = ((train[feat][idx_stop] - mean) / std, train['y'][idx_stop])
        model = tf.keras.Sequential([
            tf.keras.layers.Input(shape=Xtr.shape[1:]),           # (16 시점, 특징 수)
            tf.keras.layers.Dropout(0.2),
            tf.keras.layers.LSTM(units),
            tf.keras.layers.Dropout(0.5),
            tf.keras.layers.Dense(32, activation='relu'),
            tf.keras.layers.Dense(len(classes), activation='softmax')])
        model.compile(optimizer='adam', loss='sparse_categorical_crossentropy', metrics=['accuracy'])
        # NONE이 다른 동작보다 훨씬 많으므로 클래스별 개수에 반비례하는 가중치를 준다 (--keep일 때)
        counts = np.bincount(ytr, minlength=len(classes))
        cw = {i: len(ytr) / (len(classes) * c) for i, c in enumerate(counts) if c} if args.keep else None
        hist = model.fit(Xtr, ytr, epochs=300, batch_size=64, validation_data=stop_data, verbose=0, class_weight=cw,
                         callbacks=[tf.keras.callbacks.EarlyStopping(patience=25, restore_best_weights=True)])
        pred = model.predict(Xva, verbose=0).argmax(1)
        acc = float((pred == test['y']).mean())
        cm = confusion_matrix(test['y'], pred, labels=range(len(classes))).tolist()
        name = 'A_tip (검지 끝 이동)' if feat == 'X_tip' else 'B_full (전체 관절+이동량)'
        results[name] = dict(val_accuracy=round(acc, 4), epochs=len(hist.history['loss']),
                             params=int(model.count_params()), confusion_matrix=cm,
                             holdout=args.holdout)
        print(f'\n=== {name}: 채점 정확도 {acc:.1%}  (에폭 {len(hist.history["loss"])}, 파라미터 {model.count_params()})')
        for c, row in zip(classes, cm):
            print(f'  {c:31} {row}')
        print(classification_report(test['y'], pred, labels=range(len(classes)), target_names=classes, digits=3, zero_division=0))
        if feat == 'X_full' and args.save_model:
            model.save(args.save_model)
            np.savez(Path(args.save_model).with_suffix('.norm.npz'), mean=mean, std=std, classes=np.array(classes))

    Path(args.out).write_text(json.dumps(dict(classes=classes, results=results), ensure_ascii=False, indent=2), encoding='utf-8')
    print('저장:', args.out)


if __name__ == '__main__':
    main()
