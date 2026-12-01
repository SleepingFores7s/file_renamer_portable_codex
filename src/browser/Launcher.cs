using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class Launcher {
    private static readonly string Token = Guid.NewGuid().ToString("N");
    private static readonly Stack<List<RenameEntry>> RenameHistory = new Stack<List<RenameEntry>>();
    private static readonly List<string> EntriesInQueue = new List<string>();
    private static readonly HashSet<string> FoldersInQueue = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
    private static readonly Regex Tagged = new Regex(@"(?<![a-z0-9])(?:(?:s(?<season>[0-9]{1,3})[ ._-]*e|episodes?[ ._#-]*|ep[ ._#-]*|e)[ ._#]*([0-9]+)|(?<season>[0-9]{1,2})x([0-9]{1,3}))(?![a-z0-9])", RegexOptions.IgnoreCase);
    private static readonly Regex Trailing = new Regex(@"^(?:(?<title>.*?)[\s._-]+)?(?<number>[0-9]{1,3})(?:\s*\[[^\[\]]*\])*\s*$");
    private static readonly Regex Invalid = new Regex(@"[<>:""/\\|?*\x00-\x1f]|^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³]) *(?:\.|$)", RegexOptions.IgnoreCase);
    private static DateTime lastRequest = DateTime.UtcNow;
    private static bool running = true;
    private static WindowsInput input;
    private static string presetPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "File Renamer Portable", "presets.json");
    private static readonly System.Threading.Mutex PresetLock =
        new System.Threading.Mutex(false, @"Local\FileRenamerPortable.Presets");

    public sealed class Request {
        public string action { get; set; }
        public int dropLeft { get; set; }
        public int dropTop { get; set; }
        public int dropWidth { get; set; }
        public int dropHeight { get; set; }
        public string presetName { get; set; }
        public string pattern { get; set; }
        public int season { get; set; }
        public bool keepDetectedSeason { get; set; }
        public int digits { get; set; }
        public string[] ids { get; set; }
        public string episode { get; set; }
        public Dictionary<string, string> confirmed { get; set; }
    }

    public sealed class NamingPreset {
        public string name { get; set; }
        public string pattern { get; set; }
        public int season { get; set; }
        public int digits { get; set; }
        public bool keepDetectedSeason { get; set; }
    }

    private sealed class RenameEntry {
        public readonly string Original;
        public readonly string Renamed;
        public readonly string EpisodeOverride;
        public readonly long Length;
        public readonly DateTime LastWriteUtc;

        public RenameEntry(string original, string renamed, string episodeOverride) {
            Original = original;
            Renamed = renamed;
            EpisodeOverride = episodeOverride;
            var file = new FileInfo(original);
            Length = file.Length;
            LastWriteUtc = file.LastWriteTimeUtc;
        }
    }

    private sealed class Row {
        public string id { get; set; }
        public string original { get; set; }
        public string type { get; set; }
        public bool isFolder { get; set; }
        public string folder { get; set; }
        public string episode { get; set; }
        public string target { get; set; }
        public string status { get; set; }
        public bool ready { get { return status == "Ready"; } }
    }

    [STAThread]
    private static void Main(string[] args) {
        WindowsInput.EnablePerMonitorDpi();
        Application.EnableVisualStyles();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try {
            input = new WindowsInput();
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string origin = "http://127.0.0.1:" + port;
            string url = origin + "/" + Token + "/";
#if LAUNCHER_TEST
            if (args.Length >= 2 && args[0] == "--test-url") {
                presetPath = Path.Combine(Path.GetDirectoryName(args[1]), "presets.json");
                AddPaths(args.Skip(2), new List<string>());
                File.WriteAllText(args[1], url);
            } else
#endif
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

            while (running && DateTime.UtcNow - lastRequest < TimeSpan.FromMinutes(5)) {
                if (!listener.Pending()) {
                    System.Threading.Thread.Sleep(15);
                    continue;
                }
                using (var client = listener.AcceptTcpClient()) {
                    client.ReceiveTimeout = 2000;
                    client.SendTimeout = 2000;
                    try { Serve(client.GetStream(), origin); }
                    catch (IOException) {}
                    catch (SocketException) {}
                }
            }
        } catch (Exception error) {
            MessageBox.Show(error.Message, "Episode Renamer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        } finally {
            listener.Stop();
            if (input != null) input.Dispose();
        }
    }

    private static void Serve(Stream stream, string origin) {
        var header = new List<byte>();
        while (header.Count < 16384) {
            int b = stream.ReadByte();
            if (b < 0) return;
            header.Add((byte)b);
            int n = header.Count;
            if (n >= 4 && header[n-4] == 13 && header[n-3] == 10 && header[n-2] == 13 && header[n-1] == 10) break;
        }
        var lines = Encoding.ASCII.GetString(header.ToArray()).Split(new[] {"\r\n"}, StringSplitOptions.None);
        var parts = lines[0].Split(' ');
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1)) {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line.Substring(0, colon)] = line.Substring(colon + 1).Trim();
        }
        string host;
        if (parts.Length != 3 || !headers.TryGetValue("Host", out host) || "http://" + host != origin) {
            Reply(stream, "400 Bad Request", "text/plain", "Invalid request");
            return;
        }
        string route = "/" + Token + "/";
        if (parts[0] == "GET" && parts[1] == route) {
            lastRequest = DateTime.UtcNow;
            using (var page = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("index.html"))) {
                Reply(stream, "200 OK", "text/html", page.ReadToEnd());
            }
        } else if (parts[0] == "POST" && parts[1] == route + "api") {
            string requestOrigin, contentType, length;
            int size;
            if (!headers.TryGetValue("Origin", out requestOrigin) || requestOrigin != origin
                    || !headers.TryGetValue("Content-Type", out contentType) || contentType != "application/json"
                    || headers.ContainsKey("Transfer-Encoding") || !headers.TryGetValue("Content-Length", out length)
                    || !int.TryParse(length, out size) || size < 1 || size > 1024 * 1024) {
                Reply(stream, "403 Forbidden", "text/plain", "Invalid request");
                return;
            }
            var body = new byte[size];
            for (int offset = 0; offset < size;) {
                int read = stream.Read(body, offset, size - offset);
                if (read == 0) return;
                offset += read;
            }
            try {
                var response = Handle(Json.Deserialize<Request>(Encoding.UTF8.GetString(body)));
                Reply(stream, "200 OK", "application/json", Json.Serialize(response));
            } catch (Exception error) {
                Reply(stream, "400 Bad Request", "application/json", Json.Serialize(new { error = error.Message }));
            } finally { lastRequest = DateTime.UtcNow; }
        } else {
            Reply(stream, "404 Not Found", "text/plain", "Not found");
        }
    }

    private static void Reply(Stream stream, string status, string type, string body) {
        byte[] content = Encoding.UTF8.GetBytes(body);
        byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type
            + "; charset=utf-8\r\nContent-Length: " + content.Length
            + "\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer"
            + "\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'\r\n\r\n");
        stream.Write(header, 0, header.Length);
        stream.Write(content, 0, content.Length);
    }

    private static object Handle(Request request) {
        var messages = new List<string>();
        string[] paths;
        while (input.TryTakeDrop(out paths)) AddPaths(paths, messages);
        var ids = request.ids ?? new string[0];
        List<NamingPreset> presets = null;
        string savedPreset = null;
        switch (request.action) {
            case "preview": break;
            case "presets":
                presets = ReadPresets();
                break;
            case "savePreset":
                savedPreset = (request.presetName ?? "").Trim();
                if (savedPreset.Length == 0 || savedPreset.Length > 60 || savedPreset.Any(Char.IsControl))
                    throw new ArgumentException("Enter a preset name of 1–60 characters.");
                if (request.pattern == null || request.pattern.Length > 240
                        || Regex.Matches(request.pattern, @"\{episode\}").Count != 1)
                    throw new ArgumentException("Use {episode} exactly once in the filename pattern.");
                if (request.season < 0 || request.season > 999 || request.digits < 1 || request.digits > 9)
                    throw new ArgumentException("Enter a season from 0 to 999 and episode digits from 1 to 9.");
                presets = UpdatePresets(savedPreset, new NamingPreset {
                    name = savedPreset, pattern = request.pattern, season = request.season,
                    digits = request.digits, keepDetectedSeason = request.keepDetectedSeason
                });
                messages.Add("Saved naming preset “" + savedPreset + "”.");
                break;
            case "deletePreset":
                string deletedPreset = (request.presetName ?? "").Trim();
                if (deletedPreset.Length == 0) throw new ArgumentException("Choose a saved preset.");
                presets = UpdatePresets(deletedPreset, null);
                messages.Add("Removed naming preset “" + deletedPreset + "”.");
                break;
            case "pickFiles":
                Add(input.PickFiles());
                break;
            case "pickFolder":
                string folder = input.PickFolder();
                if (folder != null) AddPaths(new[] { folder }, messages);
                break;
            case "armDropZone":
                input.ArmDropZone(request.dropLeft, request.dropTop, request.dropWidth, request.dropHeight);
                break;

            case "clearAll":
                EntriesInQueue.Clear();
                FoldersInQueue.Clear();
                Overrides.Clear();
                break;
            case "clearSelected":
                foreach (string id in ids) {
                    EntriesInQueue.Remove(id);
                    FoldersInQueue.Remove(id);
                    Overrides.Remove(id);
                }
                break;
            case "episode":
                if (ids.Length != 1 || !EntriesInQueue.Contains(ids[0]) || FoldersInQueue.Contains(ids[0])) throw new ArgumentException("Select one file.");
                string episode = (request.episode ?? "").Trim();
                if (episode == "") Overrides.Remove(ids[0]);
                else if (Regex.IsMatch(episode, @"^[0-9]{1,9}$")) Overrides[ids[0]] = episode;
                else throw new ArgumentException("Enter up to nine digits.");
                break;
            case "rename":
                var selectedIds = request.ids == null ? null : new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
                var ready = Preview(request).Where(row => row.ready && (selectedIds == null || selectedIds.Contains(row.id))).ToList();
                var confirmed = request.confirmed ?? new Dictionary<string, string>();
                if (ready.Count != confirmed.Count || ready.Any(row => !confirmed.ContainsKey(row.id) || confirmed[row.id] != row.target))
                    throw new InvalidOperationException("The preview changed. Refresh it before renaming.");
                var batch = new List<RenameEntry>();
                foreach (var row in ready) {
                    try {
                        string episodeOverride;
                        Overrides.TryGetValue(row.id, out episodeOverride);
                        var entry = new RenameEntry(row.id, Path.Combine(row.folder, row.target), episodeOverride);
                        File.Move(entry.Original, entry.Renamed);
                        batch.Add(entry);
                        EntriesInQueue.Remove(row.id);
                        Overrides.Remove(row.id);

                    } catch (IOException error) { messages.Add(row.original + " — " + error.Message); }
                    catch (UnauthorizedAccessException error) { messages.Add(row.original + " — " + error.Message); }
                }
                if (batch.Count > 0) RenameHistory.Push(batch);
                messages.Insert(0, String.Format("Renamed {0} of {1} files.", batch.Count, ready.Count));
                break;
            case "undo":
                UndoLastRename(messages);
                break;
            case "exit":
                running = false;
                break;
            default: throw new ArgumentException("Unknown action.");
        }
        return new {
            rows = Preview(request),
            messages = messages,
            dropZoneActive = input.DropZoneActive,
            presets,
            savedPreset,
            undoCount = RenameHistory.Count == 0 ? 0 : RenameHistory.Peek().Count
        };
    }

    private static List<NamingPreset> ReadPresets() {
        try {
            return Json.Deserialize<List<NamingPreset>>(File.ReadAllText(presetPath))
                ?? new List<NamingPreset>();
        } catch (FileNotFoundException) {
            return new List<NamingPreset>();
        } catch (DirectoryNotFoundException) {
            return new List<NamingPreset>();
        }
    }

    private static List<NamingPreset> UpdatePresets(string name, NamingPreset preset) {
        try {
            if (!PresetLock.WaitOne(TimeSpan.FromSeconds(5)))
                throw new IOException("Presets are busy. Try saving again.");
        } catch (System.Threading.AbandonedMutexException) {
            // The previous writer exited. Read the last complete file.
        }
        try {
            var presets = ReadPresets();
            int index = presets.FindIndex(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.name, name));
            if (preset == null) {
                if (index < 0) return presets;
                presets.RemoveAt(index);
            } else if (index < 0) {
                presets.Add(preset);
            } else {
                presets[index] = preset;
            }

            presets.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.name, right.name));

            Directory.CreateDirectory(Path.GetDirectoryName(presetPath));
            string temporary = presetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, Json.Serialize(presets), Encoding.UTF8);
                if (File.Exists(presetPath)) File.Replace(temporary, presetPath, null);
                else File.Move(temporary, presetPath);
            } finally {
                File.Delete(temporary);
            }
            return presets;
        } finally {
            PresetLock.ReleaseMutex();
        }
    }

    private static void UndoLastRename(List<string> messages) {
        if (RenameHistory.Count == 0) return;
        var batch = RenameHistory.Peek();
        int total = batch.Count;
        var restored = new List<string>();
        for (int i = batch.Count - 1; i >= 0; i--) {
            var entry = batch[i];
            try {
                var file = new FileInfo(entry.Renamed);
                if (file.Length != entry.Length || file.LastWriteTimeUtc != entry.LastWriteUtc) {
                    throw new IOException("The renamed file has changed since the batch ran.");
                }
                File.Move(entry.Renamed, entry.Original);
                batch.RemoveAt(i);
                EntriesInQueue.RemoveAll(path => StringComparer.OrdinalIgnoreCase.Equals(path, entry.Renamed));
                Overrides.Remove(entry.Renamed);
                if (entry.EpisodeOverride != null) Overrides[entry.Original] = entry.EpisodeOverride;
                restored.Add(entry.Original);
            } catch (IOException error) { messages.Add(Path.GetFileName(entry.Renamed) + " — " + error.Message); }
            catch (UnauthorizedAccessException error) { messages.Add(Path.GetFileName(entry.Renamed) + " — " + error.Message); }
        }
        if (batch.Count == 0) RenameHistory.Pop();
        restored.Reverse();
        Add(restored);
        messages.Insert(0, String.Format("Restored {0} of {1} original filenames.", restored.Count, total));
    }

    private static void AddPaths(IEnumerable<string> paths, List<string> messages) {
        var folders = new Stack<string>();
        var entries = new List<string>();
        foreach (var path in paths) {
            if (Directory.Exists(path)) folders.Push(path);
            else if (File.Exists(path)) entries.Add(path);
        }
        while (folders.Count != 0) {
            string folder = folders.Pop();
            entries.Add(folder);
            FoldersInQueue.Add(folder);
            try {
                entries.AddRange(Directory.GetFiles(folder));
                foreach (string child in Directory.GetDirectories(folder)) {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) folders.Push(child);
                }
            } catch (IOException error) { messages.Add(folder + " — " + error.Message); }
            catch (UnauthorizedAccessException error) { messages.Add(folder + " — " + error.Message); }
        }
        Add(entries.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
    }

    private static void Add(IEnumerable<string> paths) {
        var known = new HashSet<string>(EntriesInQueue, StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths) {
            if (!FoldersInQueue.Contains(path) && StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(path), "Thumbs.db")) continue;
            if (known.Add(path)) EntriesInQueue.Add(path);
        }
    }

    private static List<Row> Preview(Request request) {
        var rows = new List<Row>();
        var destinations = new Dictionary<string, List<Row>>(StringComparer.OrdinalIgnoreCase);
        string pattern = request.pattern ?? "";
        foreach (var source in EntriesInQueue) {
            bool isFolder = FoldersInQueue.Contains(source);
            string name = Path.GetFileName(source);
            string extension = isFolder ? "" : Path.GetExtension(source);
            var row = new Row {
                id = source, original = String.IsNullOrEmpty(name) ? source : name,
                folder = Path.GetDirectoryName(source), isFolder = isFolder,
                type = isFolder ? "Folder" : extension.Length > 0 ? extension.Substring(1).ToUpperInvariant() : "File"
            };
            rows.Add(row);
            if (isFolder) {
                row.status = "—";
                continue;
            }
            string title = Path.GetFileNameWithoutExtension(source);
            int season = Math.Max(0, Math.Min(request.season, 999));
            var tagged = Tagged.Match(title);
            if (tagged.Success && !Regex.IsMatch(title, @"(?i)(?<![a-z0-9])(?:s[0-9]+[ ._-]*)?e[0-9]+e[0-9]+")) {
                string rest = title.Substring(tagged.Index + tagged.Length);
                if (!tagged.NextMatch().Success && !Regex.IsMatch(rest, @"(?i)^[ ._]*(?:[-–+&/,]|\band\b)[ ._]*(?:e[ ._#-]*)?[0-9]")) {
                    row.episode = tagged.Groups[1].Success ? tagged.Groups[1].Value : tagged.Groups[2].Value;
                    if (request.keepDetectedSeason && tagged.Groups["season"].Success)
                        season = int.Parse(tagged.Groups["season"].Value, CultureInfo.InvariantCulture);
                }
                title = title.Substring(0, tagged.Index).TrimEnd(' ', '.', '_', '-');
            } else if (!tagged.Success && !Regex.IsMatch(title, @"(?i)(?<![a-z0-9])(?:s[0-9]+[ ._-]*)?e[0-9]+e[0-9]+")) {
                var trailing = Trailing.Match(title);
                if (trailing.Success) {
                    title = trailing.Groups["title"].Value.TrimEnd(' ', '.', '_', '-');
                    if (!Regex.IsMatch(title, @"(?:^|[\s._-])[0-9]+\s*$")) row.episode = trailing.Groups["number"].Value;
                }
            }
            string manual;
            if (Overrides.TryGetValue(source, out manual)) row.episode = manual;
            if (row.episode == null) { row.status = "Set episode"; continue; }
            if (Regex.Matches(pattern, @"\{episode\}").Count != 1) { row.status = "Check pattern"; continue; }
            string number = row.episode.TrimStart('0');
            if (number.Length == 0) number = "0";
            string stem = pattern.Replace("{episode}", number.PadLeft(Math.Max(1, Math.Min(request.digits, 9)), '0'))
                .Replace("{season}", season.ToString("D2", CultureInfo.InvariantCulture))
                .Replace("{title}", title).Trim();
            row.target = stem + extension;
            if (Invalid.IsMatch(row.target) || stem.EndsWith(".") || row.target.Length > 255) {
                row.status = "Invalid name";
                continue;
            }
            string destination = Path.Combine(row.folder, row.target);
            if (StringComparer.OrdinalIgnoreCase.Equals(destination, source)) {
                row.status = row.target == row.original ? "Already named" : "Case-only change";
                continue;
            }
            if (File.Exists(destination) || Directory.Exists(destination)) {
                row.status = "Name already exists";
                continue;
            }
            row.status = "Ready";
            List<Row> group;
            if (!destinations.TryGetValue(destination, out group)) destinations[destination] = group = new List<Row>();
            group.Add(row);
        }
        foreach (var group in destinations.Values.Where(group => group.Count > 1))
            foreach (var row in group) row.status = "Duplicate target";
        return rows;
    }
}
