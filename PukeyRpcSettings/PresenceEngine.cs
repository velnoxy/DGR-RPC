using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace PukeyRpcSettings
{
    /// <summary>
    /// Discord Rich Presence over the local IPC pipe (no token, no account access).
    /// Reads state.json (written by the Lua mod) and config.json, then sends SET_ACTIVITY.
    /// Throttled (min 15s), change-only, auto-reconnect, clears presence when the game closes or the switch is off.
    /// </summary>
    internal sealed class PresenceEngine : IDisposable
    {
        private readonly string _modDir;
        private Thread? _thread;
        private volatile bool _stop;
        private NamedPipeClientStream? _pipe;

        public volatile bool Connected;
        public volatile bool GameRunning;
        public volatile string Details = "";
        public volatile string State = "";

        private ConfigService _cfg;
        private DateTime _cfgStamp = DateTime.MinValue;
        private string? _lastKey;
        private string? _pendingKey;
        private JsonObject? _pending;
        private DateTime _lastSend = DateTime.MinValue;
        private DateTime _lastConnTry = DateTime.MinValue;
        private long _sessionStart;
        private long? _matchStart;
        private string _prevScreen = "";
        private bool _wasGame;

        public PresenceEngine(string modDir)
        {
            _modDir = modDir;
            _cfg = new ConfigService(modDir);
        }

        public void Start()
        {
            if (_thread is { IsAlive: true }) return;
            _stop = false;
            _thread = new Thread(Loop) { IsBackground = true, Name = "PresenceEngine" };
            _thread.Start();
        }

        public void Reconnect() { ClosePipe(); _lastKey = null; _lastConnTry = DateTime.MinValue; }

        public void Dispose()
        {
            _stop = true;
            try { _thread?.Join(3000); } catch { }
            try { if (_pipe != null) SetActivity(null); } catch { }
            ClosePipe();
        }

        private void Loop()
        {
            while (!_stop)
            {
                try { Tick(); }
                catch (Exception e) { Log("tick: " + e.Message); ClosePipe(); }
                for (int i = 0; i < 20 && !_stop; i++) Thread.Sleep(100);
            }
        }

        private void Tick()
        {
            ReloadConfigIfChanged();
            string proc = _cfg.Str("gameProcess", "PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping");
            var gameProcs = Process.GetProcessesByName(proc);
            GameRunning = gameProcs.Length > 0;
            if (GameRunning)
            {
                // The timer follows the REAL start of the game process, so it survives app restarts and never resets.
                try { _sessionStart = new DateTimeOffset(gameProcs[0].StartTime.ToUniversalTime()).ToUnixTimeSeconds(); } catch { }
            }
            foreach (var gp in gameProcs) gp.Dispose();

            if (!GameRunning)
            {
                // game closed: clear once, keep the pipe state tidy
                if (_wasGame) { try { if (_pipe != null) SetActivity(null); } catch { } ClosePipe(); _lastKey = null; _matchStart = null; _prevScreen = ""; }
                _wasGame = false; Details = ""; State = ""; Connected = false;
                return;
            }
            if (!_wasGame) { _wasGame = true; _sessionStart = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }

            BuildPending();

            if (_pipe == null && (DateTime.UtcNow - _lastConnTry).TotalSeconds >= 10)
            {
                _lastConnTry = DateTime.UtcNow;
                if (Connect()) _lastKey = null;
            }
            Connected = _pipe != null;
            if (_pipe == null) return;

            bool enabled = _cfg.Bool("enabled", true);
            if (!enabled)
            {
                if (_lastKey != "__cleared__") { try { SetActivity(null); _lastKey = "__cleared__"; _lastSend = DateTime.UtcNow; Log("presence cleared (disabled)"); } catch { ClosePipe(); } }
                return;
            }
            int minSend = Math.Max(5, _cfg.Int("updateSeconds", 15));
            if (_pending != null && _pendingKey != _lastKey && (DateTime.UtcNow - _lastSend).TotalSeconds >= minSend)
            {
                try
                {
                    SetActivity(_pending); _lastKey = _pendingKey; _lastSend = DateTime.UtcNow;
                    Log("sent: " + Details);
                }
                catch (Exception e) { Log("send failed: " + e.Message); ClosePipe(); }
            }
        }

        private void ReloadConfigIfChanged()
        {
            try
            {
                var f = Path.Combine(_modDir, "config.json");
                var stamp = File.GetLastWriteTimeUtc(f);
                if (stamp == _cfgStamp) return;
                var c = new ConfigService(_modDir); c.Load();
                _cfg = c; _cfgStamp = stamp; Log("config reloaded");
            }
            catch (Exception e) { Log("config reload failed: " + e.Message); }
        }

        private JsonNode? ReadState()
        {
            try
            {
                var f = Path.Combine(_modDir, "state.json");
                if (!File.Exists(f)) return null;
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return JsonNode.Parse(fs);
            }
            catch { return null; }
        }

        private void BuildPending()
        {
            var s = ReadState();
            if (s == null) return;
            string screen = s["screen"]?.GetValue<string>() ?? "menu";
            if (screen == "match" && _prevScreen != "match") _matchStart = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (screen != "match") _matchStart = null;
            _prevScreen = screen;

            string lang = _cfg.Str("language", "TR").ToUpperInvariant() == "EN" ? "EN" : "TR";
            // Pause menu: use the "pause" template when the game menu is open (and the template exists);
            // the real screen (menu/search/match) still drives the match logic above.
            bool paused = s["paused"]?.GetValue<bool>() ?? false;
            string tplScreen = paused && !string.IsNullOrEmpty(_cfg.Template(lang, "pause", "details")) ? "pause" : screen;
            string tDetails = _cfg.Template(lang, tplScreen, "details");
            string tState = _cfg.Template(lang, tplScreen, "state");
            if (string.IsNullOrEmpty(tDetails)) return;

            var act = new JsonObject { ["details"] = Clip(Fill(tDetails, s)) };
            if (tplScreen != "match" || _cfg.Bool("showIntoxication", true))
            {
                var st = Clip(Fill(tState, s));
                if (st != null) act["state"] = st;
            }

            var assets = new JsonObject();
            var big = _cfg.Str("userImageUrl");
            if (string.IsNullOrEmpty(big)) big = _cfg.Str("defaultImageKey");
            if (!string.IsNullOrEmpty(big)) { assets["large_image"] = big; var lt = Clip(_cfg.Str("imageText")); if (lt != null) assets["large_text"] = lt; }
            if (assets.Count > 0) act["assets"] = assets;

            if (_cfg.Bool("showTimestamp", true))
            {
                // "session" (default): one timer from the moment the game opened, never resets on screen changes.
                // "match": restarts every time a Femme match begins.
                bool perMatch = _cfg.Str("timestampMode", "session").Equals("match", StringComparison.OrdinalIgnoreCase);
                act["timestamps"] = new JsonObject { ["start"] = perMatch ? (_matchStart ?? _sessionStart) : _sessionStart };
            }

            var sb = _cfg.Obj("storeButton");
            if ((sb["enabled"]?.GetValue<bool>() ?? false) && Uri.TryCreate(sb["url"]?.GetValue<string>(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            {
                var label = Clip(sb["label"]?.GetValue<string>() ?? "Steam") ?? "Steam";
                act["buttons"] = new JsonArray(new JsonObject { ["label"] = label[..Math.Min(label.Length, 32)], ["url"] = u.ToString() });
            }

            _pending = act; _pendingKey = act.ToJsonString();
            Details = act["details"]?.GetValue<string>() ?? ""; State = act["state"]?.GetValue<string>() ?? "";
        }

        private static readonly Regex Var = new(@"\{(\w+)\}", RegexOptions.Compiled);
        private static string Fill(string tpl, JsonNode s) => Var.Replace(tpl, m =>
        {
            var v = s[m.Groups[1].Value];
            return v == null ? "?" : v.ToString();
        });

        private static string? Clip(string? t)
        {
            if (string.IsNullOrEmpty(t)) return null;
            if (t.Length < 2) t += " ";
            return t.Length > 128 ? t[..127] + "…" : t;
        }

        // ---------- IPC ----------
        private bool Connect()
        {
            for (int i = 0; i <= 9; i++)
            {
                NamedPipeClientStream? p = null;
                try
                {
                    p = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                    p.Connect(250);
                    _pipe = p;
                    Send(0, new JsonObject { ["v"] = 1, ["client_id"] = _cfg.Str("applicationId") });
                    ReadFrame(); // READY
                    Log($"connected on discord-ipc-{i}");
                    return true;
                }
                catch { try { p?.Dispose(); } catch { } _pipe = null; }
            }
            return false;
        }

        private void SetActivity(JsonObject? activity)
        {
            Send(1, new JsonObject
            {
                ["cmd"] = "SET_ACTIVITY",
                ["args"] = new JsonObject { ["pid"] = Environment.ProcessId, ["activity"] = activity?.DeepClone() },
                ["nonce"] = Guid.NewGuid().ToString()
            });
            ReadFrame();
        }

        private void Send(int op, JsonObject obj)
        {
            var body = Encoding.UTF8.GetBytes(obj.ToJsonString());
            var buf = new byte[8 + body.Length];
            BitConverter.GetBytes(op).CopyTo(buf, 0);
            BitConverter.GetBytes(body.Length).CopyTo(buf, 4);
            body.CopyTo(buf, 8);
            _pipe!.Write(buf, 0, buf.Length); _pipe.Flush();
        }

        private string ReadFrame()
        {
            var head = ReadExact(8);
            int len = BitConverter.ToInt32(head, 4);
            return len > 0 ? Encoding.UTF8.GetString(ReadExact(len)) : "";
        }

        private byte[] ReadExact(int n)
        {
            var buf = new byte[n]; int got = 0;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            while (got < n)
            {
                int r = _pipe!.ReadAsync(buf, got, n - got, cts.Token).GetAwaiter().GetResult();
                if (r <= 0) throw new IOException("pipe closed");
                got += r;
            }
            return buf;
        }

        private void ClosePipe() { try { _pipe?.Dispose(); } catch { } _pipe = null; Connected = false; }

        private static readonly object LogLock = new();
        private void Log(string m)
        {
            try
            {
                lock (LogLock)
                {
                    var f = Path.Combine(_modDir, "bridge.log");
                    if (File.Exists(f) && new FileInfo(f).Length > 200 * 1024) File.Delete(f);
                    File.AppendAllText(f, $"{DateTime.Now:HH:mm:ss} {m}\r\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }
}
