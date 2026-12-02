"""웹캠 진단: 카메라 번호별로 화면이 들어오는지, 밝기, MediaPipe가 손을 찾는지 출력 (사진은 저장 안 함)."""
import time
from pathlib import Path
import cv2
import mediapipe as mp

opt = mp.tasks.vision.HandLandmarkerOptions(
    base_options=mp.tasks.BaseOptions(model_asset_path=str(Path(__file__).resolve().parent / 'models' / 'hand_landmarker.task')),
    running_mode=mp.tasks.vision.RunningMode.IMAGE, num_hands=2, min_hand_detection_confidence=0.3)
print('손을 카메라 앞에 펴서 보여주세요. 카메라마다 4초씩 확인합니다.')
for idx in (0, 1):
    cap = cv2.VideoCapture(idx)
    if not cap.isOpened():
        print(f'[카메라 {idx}] 열기 실패')
        continue
    frames, t0 = [], time.time()
    while time.time() - t0 < 4:
        ok, f = cap.read()
        if ok:
            frames.append(f)
    cap.release()
    if not frames:
        print(f'[카메라 {idx}] 화면 0장')
        continue
    f = frames[-1]
    with mp.tasks.vision.HandLandmarker.create_from_options(opt) as det:
        hands = [len(det.detect(mp.Image(image_format=mp.ImageFormat.SRGB,
                                         data=cv2.cvtColor(x, cv2.COLOR_BGR2RGB))).hand_landmarks) for x in frames[-10:]]
    print(f'[카메라 {idx}] 화면 {len(frames)}장, 크기 {f.shape[1]}x{f.shape[0]}, 평균 밝기 {f.mean():.0f} (0=검정, 255=흰색), '
          f'마지막 10장 손 개수 {hands}')
