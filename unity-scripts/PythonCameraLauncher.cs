using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Starts the Python recognizer (webcam + MediaPipe + Unity preview bridge) when Play begins,
// and stops it when Play ends. Skips launching if a Python bridge is already serving.
public class PythonCameraLauncher : MonoBehaviour {
    public enum Recognizer {
        Lstm,   // realtime_combat.py: Jester LSTM attack + HaGRID MLP defense (setup-lstm.ps1)
        Rule,   // app.py: rule-based gestures (setup-python.ps1)
    }
    public bool autoStart = true;
    public Recognizer recognizer = Recognizer.Lstm;
    [Tooltip("Extra arguments appended to the script command line.")]
    public string extraArguments = "";
    public int previewPort = 5056;
    Process process;

    string Script => recognizer == Recognizer.Lstm ? "realtime_combat.py" : "app.py";
    string Arguments => (recognizer == Recognizer.Lstm ? "--udp --no-preview" : "--no-preview")
        + $" --preview-port {previewPort} {extraArguments}";

    void Awake() {
        if (!autoStart) return;
        #if !(UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN)
        Debug.LogWarning("[PythonCamera] Auto start is Windows only. Run run-unity-camera.ps1 manually.");
        return;
        #else
        if (PortInUse(previewPort)) {
            Debug.Log($"[PythonCamera] Port {previewPort} already serving; using the running Python process.");
            return;
        }
        string root = FindRepoRoot();
        if (root == null) {
            Debug.LogWarning("[PythonCamera] .venv/Scripts/python.exe not found. Run "
                + (recognizer == Recognizer.Lstm ? "setup-lstm.ps1" : "setup-python.ps1") + " first.");
            return;
        }
        var info = new ProcessStartInfo {
            FileName = Path.Combine(root, ".venv", "Scripts", "python.exe"),
            Arguments = $"-u {Script} {Arguments}",
            WorkingDirectory = Path.Combine(root, "python"),
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";   // Korean/★ log lines
        info.EnvironmentVariables["TF_CPP_MIN_LOG_LEVEL"] = "2";    // hide TensorFlow info spam
        try {
            process = Process.Start(info);
            process.OutputDataReceived += (_, e) => { if (e.Data != null) Debug.Log("[PythonCamera] " + e.Data); };
            // MediaPipe/TensorFlow write routine info to stderr; only surface real failures as warnings.
            process.ErrorDataReceived += (_, e) => {
                if (e.Data == null) return;
                bool failure = e.Data.Contains("Error") || e.Data.Contains("Traceback") || e.Data.StartsWith("  File ");
                if (failure) Debug.LogWarning("[PythonCamera] " + e.Data); else Debug.Log("[PythonCamera] " + e.Data);
            };
            process.BeginOutputReadLine(); process.BeginErrorReadLine();
            Debug.Log($"[PythonCamera] Started {Script} (pid {process.Id}).");
        } catch (System.Exception error) {
            Debug.LogError("[PythonCamera] Failed to start Python: " + error.Message);
            process = null;
        }
        #endif
    }

    static string FindRepoRoot() {
        var dir = new DirectoryInfo(Application.dataPath);
        for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent) {
            if (File.Exists(Path.Combine(dir.FullName, ".venv", "Scripts", "python.exe")) &&
                Directory.Exists(Path.Combine(dir.FullName, "python")))
                return dir.FullName;
        }
        return null;
    }

    static bool PortInUse(int port) {
        try {
            using (var client = new TcpClient()) {
                var connect = client.BeginConnect("127.0.0.1", port, null, null);
                bool ok = connect.AsyncWaitHandle.WaitOne(150) && client.Connected;
                if (ok) client.EndConnect(connect);
                return ok;
            }
        } catch { return false; }
    }

    void Stop() {
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(); } catch { }
        process.Dispose(); process = null;
        Debug.Log("[PythonCamera] Stopped.");
    }
    void OnApplicationQuit() { Stop(); }
    void OnDestroy() { Stop(); }
}
