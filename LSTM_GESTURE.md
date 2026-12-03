# 학습 기반 손동작 인식 — 공격 4 (한 손, LSTM) + 방어 4 (양손, MLP)

기존 규칙 기반(`python/app.py`, 양손 손모양+궤적)과 별도로, **공개 데이터셋으로 학습한 모델**로 공격/방어 8동작을 인식해 Unity로 보냅니다.

```
웹캠 → MediaPipe Hand Landmarker (손마다 21점, 재학습 X)
     ├─ 손 1개 → 최근 16프레임(12fps ≈ 1.3초) 움직임 → 공격 LSTM  (Jester로 학습)
     └─ 손 2개 → 현재 프레임 양손 자세          → 방어 MLP   (HaGRID로 학습)
     → 확정 규칙(확신 기준·연속 프레임·쿨다운·방어 재무장) → UDP 5055 → Unity
```

## 실행 (Windows PowerShell, 저장소 루트)

```powershell
powershell -ExecutionPolicy Bypass -File .\setup-lstm.ps1        # 처음 한 번: 기존 환경 + TensorFlow
powershell -ExecutionPolicy Bypass -File .\run-lstm-camera.ps1   # 웹캠 인식 + Unity 전송
```

- 카메라 창에서 **Q** 종료. 카메라 번호가 다르면 `run-lstm-camera.ps1 --camera 1`, 진단은 `python/camera_check.py`
- 기존 `run-camera.ps1`(규칙 기반)과 **동시에 실행하지 말 것** (둘 다 UDP 5055)
- Unity 없이 인식만: `cd python; ..\.venv\Scripts\python.exe realtime_combat.py` (`--udp` 없이)

## 동작 8개 (거울 화면 기준) — 그림: [docs/gesture_guide.png](docs/gesture_guide.png)

| 원소 | 공격 — **한 손만** 올리고 1~1.5초 | 방어 — **양손** 자세 0.5초 유지 |
|---|---|---|
| FIRE | 손을 내 왼쪽 → 오른쪽으로 휘두르기 | 두 팔을 가슴 앞에서 X자로 교차 |
| WATER | 손바닥을 카메라로, 손목을 축으로 손 비틀기 (손가락 옆 → 위) | 양손으로 하트 |
| AIR | 편 손을 카메라 쪽으로 뻗었다가 가슴 쪽으로 당기기 | 양손 엄지·검지로 사각 프레임 |
| EARTH | 손을 위에서 아래로 쓸어내리기 | 양손 모두 엄지·검지 펴기 |

- 방어는 자세를 풀었다 다시 잡아야 다음 방어가 나감. 모든 발동 후 1.2초 쿨다운
- 피할 동작: 반시계로 비틀기(물로 오인), 위로 휘두르기(공기로 오인)
- 공격은 동작 시작 후 약 1.5~2초, 방어는 자세 후 약 0.3초 뒤 신호가 감
- 동작↔원소 변경: `python/realtime_combat.py`의 `ATTACK_MAP`, `DEFENSE_MAP`

## UDP (PROTOCOL.md v1과 호환, 항목만 추가)

```json
{"version":1,"session":"…","seq":42,"sent_unix_ms":1791880000000,
 "element":"FIRE","hands":1,"action":"ATTACK","gesture":"Swiping Right","confidence":0.97}
```

`element`는 기존과 같아 **현재 Unity 코드 그대로 원소 효과가 나감** (`JsonUtility`가 새 항목은 무시).
공격/방어를 구분하려면 `ElementalReceiver.cs`의 `ElementPacket`에 `public string action;`을 추가하고 `Cast` 이벤트가 action도 넘기도록 변경.

## 데이터·학습·결과

| | 공격 | 방어 |
|---|---|---|
| 데이터 | [Jester](https://www.qualcomm.com/developer/software/jester-dataset) 손동작 영상 (클래스당 학습 300·검증 80개, `python/trained/labels/`) | [HaGRIDv2](https://github.com/hukenovs/hagrid) 라벨 파일의 MediaPipe 손 좌표 (이미지 미사용) |
| 전처리 | 프레임 ×2 확대 → 21점 → 누락 채움 → 16프레임 → 손목 기준·손 크기 정규화 + 손목 이동·속도 = (16, 46) | 양손 각각 손목 기준·손 크기 정규화(42+42) + 양손 상대 위치·크기 비 = 87, 좌우 반전 증강 |
| 모델 | Dropout → LSTM 64 → Dropout → Dense 32 → Softmax (파라미터 30,661) | Dense 64 → Dense 32 → Softmax (7,877) |
| 클래스 | 오른쪽 휘두르기 / 시계 회전 / 당기기 / 아래 휘두르기 + NONE(나머지 Jester 동작) | X자 / 하트 / 사진 프레임 / 엄지·검지 + NONE(다른 양손·한 손 자세) |
| 테스트 | **71.0%** (697개, 학습·멈춤판정과 분리). 4동작 재현율 77~84%, 4동작끼리는 거의 안 헷갈림. 약점: 비슷한 미사용 동작을 공격으로 오인 | **99.5%** (HaGRID 공식 test, 사람 단위 분할) |
| 참고 | 같은 조건에서 kinivi식 검지 끝 1점 입력은 58.5% → 전체 관절 특징의 근거 | 웹캠 실사용에서 4종 모두 발동 확인 |

모델 전후 비교 (`python/compare_mlp_lstm.py`, 결과 `python/results/mlp_vs_lstm_seed{42,1,2}.json`): 같은 데이터·분할·입력·학습 설정에서 LSTM(64) 층만 Flatten+Dense(64)로 바꾼 MLP와 비교, 3회 평균

| | MLP | LSTM |
|---|---|---|
| Jester 10종 정확도 | 63.2% | **70.3%** |
| 4동작+NONE 정확도 | 70.0% | **71.7%** |
| 공격 4동작 재현율 | 71.4% | **79.0%** |

재학습: `python/train_lstm.py` (Jester 전처리 npz 필요, `jester_preprocess.py`로 생성), `python/train_twohand.py` (HaGRID annotations 필요). 원본 데이터는 용량·라이선스 때문에 저장소에 넣지 않음.

주의: Jester Train/Validation 목록은 Kaggle 복제본 기준이라 공식 분할과 같은지 미확인. Jester는 좌우 반전 증강 금지(라벨이 바뀜).
