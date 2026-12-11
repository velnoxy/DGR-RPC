using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PukeyRpcSettings
{
    /// <summary>Finds the game's mod folder (install.json written by the installer, then Steam libraries).</summary>
    internal static class GameLocator
    {
        public const string GameFolder = "PUKEY_GODDESS_SHOT_TRICK";
        private static string InstallJson => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PukeyRpc", "install.json");

        public static string? Win64FromGameRoot(string root)
        {
            var p = Path.Combine(root, GameFolder, "Binaries", "Win64");
            return Directory.Exists(p) ? p : null;
        }

        public static string? FindWin64()
        {
            try
            {
                if (File.Exists(InstallJson))
                {
                    var w = JsonNode.Parse(File.ReadAllText(InstallJson))?["win64Dir"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(w) && Directory.Exists(w)) return w;
                }
            }
            catch { }
            foreach (var lib in SteamLibraries())
            {
                var w = Win64FromGameRoot(Path.Combine(lib, "steamapps", "common", GameFolder));
                if (w != null) return w;
            }
            return null;
        }

        public static void Remember(string win64)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(InstallJson)!);
                File.WriteAllText(InstallJson, new JsonObject { ["win64Dir"] = win64 }.ToJsonString(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static IEnumerable<string> SteamLibraries()
        {
            string? steam = null;
            try { steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; } catch { }
            if (string.IsNullOrEmpty(steam)) steam = @"C:\Program Files (x86)\Steam";
            steam = steam.Replace('/', '\\');
            yield return steam;
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) yield break;
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                yield return m.Groups[1].Value.Replace("\\\\", "\\");
        }
    }

    /// <summary>config.json access. Uses JsonNode so unknown fields survive; writes are atomic and BOM-less.</summary>
    internal class ConfigService
    {
        public string ModDir { get; }
        public JsonObject Root { get; private set; } = new JsonObject();
        private string Path_ => Path.Combine(ModDir, "config.json");
        private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public ConfigService(string modDir) { ModDir = modDir; }
        public bool Exists => File.Exists(Path_);

        public void Load()
        {
            Root = (JsonNode.Parse(File.ReadAllText(Path_, Encoding.UTF8)) as JsonObject) ?? new JsonObject();
        }

        public void Save()
        {
            var tmp = Path_ + ".tmp";
            File.WriteAllText(tmp, Root.ToJsonString(Opt), new UTF8Encoding(false));
            File.Move(tmp, Path_, true);
        }

        public string Str(string key, string def = "") => Root[key]?.GetValue<string>() ?? def;
        public bool Bool(string key, bool def) { try { return Root[key]?.GetValue<bool>() ?? def; } catch { return def; } }
        public int Int(string key, int def) { try { return Root[key]?.GetValue<int>() ?? def; } catch { return def; } }
        public void Set(string key, string v) => Root[key] = v;
        public void Set(string key, bool v) => Root[key] = v;
        public void Set(string key, int v) => Root[key] = v;

        public JsonObject Obj(string key)
        {
            if (Root[key] is not JsonObject o) { o = new JsonObject(); Root[key] = o; }
            return o;
        }

        public string Template(string lang, string screen, string field)
            => Root["templates"]?[lang]?[screen]?[field]?.GetValue<string>() ?? "";

        public void SetTemplate(string lang, string screen, string field, string v)
        {
            var t = Obj("templates"); if (t[lang] is not JsonObject l) { l = new JsonObject(); t[lang] = l; }
            if (l[screen] is not JsonObject s) { s = new JsonObject(); l[screen] = s; }
            s[field] = v;
        }
    }

    internal record BridgeStatus(bool Alive, bool Connected, bool Enabled, string Screen, string Details, string State, int Pid);

    internal static class BridgeControl
    {
        public static BridgeStatus Read(string modDir)
        {
            try
            {
                var f = Path.Combine(modDir, "status.json");
                if (!File.Exists(f)) return new(false, false, true, "", "", "", 0);
                using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var n = JsonNode.Parse(fs)!;
                long ts = n["ts"]?.GetValue<long>() ?? 0;
                bool fresh = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts <= 8;
                return new(fresh, fresh && (n["connected"]?.GetValue<bool>() ?? false), n["enabled"]?.GetValue<bool>() ?? true,
                    n["screen"]?.GetValue<string>() ?? "", n["details"]?.GetValue<string>() ?? "", n["state"]?.GetValue<string>() ?? "",
                    n["pid"]?.GetValue<int>() ?? 0);
            }
            catch { return new(false, false, true, "", "", "", 0); }
        }

        public static void Start(string modDir)
        {
            var psi = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{Path.Combine(modDir, "bridge.ps1")}\""
            };
            Process.Start(psi);
        }

        public static void Stop(int pid)
        {
            try { if (pid > 0) Process.GetProcessById(pid).Kill(); } catch { }
        }

        public static bool GameRunning(string processName) => Process.GetProcessesByName(processName).Length > 0;

        public static bool DiscordPipe()
        {
            try { return Directory.GetFiles(@"\\.\pipe\").Any(p => p.Contains("discord-ipc", StringComparison.OrdinalIgnoreCase)); }
            catch { return false; }
        }
    }

    /// <summary>Square-crops to 512x512 and uploads to a catbox-compatible endpoint. Returns the public URL.</summary>
    internal static class ImageUploader
    {
        public static string Prepare(string path)
        {
            using var src = Image.FromFile(path);
            using var bmp = new Bitmap(512, 512);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;
                int side = Math.Min(src.Width, src.Height);
                g.DrawImage(src, new Rectangle(0, 0, 512, 512), (src.Width - side) / 2, (src.Height - side) / 2, side, side, GraphicsUnit.Pixel);
            }
            var outPath = Path.Combine(Path.GetTempPath(), $"pukeyrpc_{Guid.NewGuid():N}.png");
            bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
            return outPath;
        }

        public static async Task<string> UploadAsync(string file, string endpoint)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException("uploadUrl must be an https URL");
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            // Many upload hosts drop connections that carry no User-Agent.
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PukeyRpc/0.1 (+Windows)");
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("fileupload"), "reqtype");
            var bytes = new ByteArrayContent(await File.ReadAllBytesAsync(file));
            bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(bytes, "fileToUpload", "image.png");
            HttpResponseMessage resp;
            try { resp = await http.PostAsync(u, form); }
            catch (Exception ex)
            {
                // surface the real cause (TLS, reset, timeout) instead of the generic wrapper message
                var root = ex; while (root.InnerException != null) root = root.InnerException;
                throw new InvalidOperationException(root.Message);
            }
            var body = (await resp.Content.ReadAsStringAsync()).Trim();
            if (!resp.IsSuccessStatusCode || !body.StartsWith("https://", StringComparison.Ordinal))
                throw new InvalidOperationException("Upload failed: " + (body.Length > 120 ? body[..120] : body));
            return body;
        }
    }
}
