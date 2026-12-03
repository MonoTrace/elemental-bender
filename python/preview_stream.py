"""Latest-frame JPEG bridge, loopback only. No second camera acquisition."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import threading
import time

class PreviewStream:
    def __init__(self, port=5056, max_fps=30):
        self._interval = 1/max_fps
        self.published = 0                 # frames encoded so far (for fps logging)
        self._next_publish = -100
        self._jpeg = None
        self._lock = threading.Lock()
        owner = self
        class Handler(BaseHTTPRequestHandler):
            def do_GET(self):
                if self.path != '/frame.jpg':
                    self.send_error(404)
                    return
                with owner._lock:
                    jpeg = owner._jpeg
                if jpeg is None:
                    self.send_error(503, 'Waiting for camera frame')
                    return
                self.send_response(200)
                self.send_header('Content-Type', 'image/jpeg')
                self.send_header('Content-Length', str(len(jpeg)))
                self.send_header('Cache-Control', 'no-store')
                self.end_headers()
                try:
                    self.wfile.write(jpeg)
                except (BrokenPipeError, ConnectionResetError):
                    pass
            def log_message(self, *args):
                pass
        self.server = ThreadingHTTPServer(('127.0.0.1', port), Handler)
        self.server.daemon_threads = True
        self.worker = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.worker.start()

    def publish(self, frame):
        # Keep encoding bounded; full-resolution input stays in MediaPipe.
        # Cap the *average* rate at max_fps. Webcam frames arrive with jitter (sometimes two
        # back to back), so a strict minimum gap would drop many of them; allow one frame of credit.
        now = time.monotonic()
        if now < self._next_publish:
            return
        self._next_publish = max(self._next_publish + self._interval, now - self._interval)
        import cv2
        width = min(480,frame.shape[1])
        small = cv2.resize(frame,(width,round(frame.shape[0]*width/frame.shape[1])))
        ok, jpeg = cv2.imencode('.jpg',small,[cv2.IMWRITE_JPEG_QUALITY,75])
        if ok:
            with self._lock:
                self._jpeg = jpeg.tobytes()
            self.published += 1

    def close(self):
        self.server.shutdown()
        self.server.server_close()
        self.worker.join(timeout=1)
