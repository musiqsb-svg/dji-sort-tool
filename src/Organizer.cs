// 정리 로직 (화면과 분리: 테스트 프로그램도 이 파일을 그대로 씀)
//
//  넣은 폴더\260823_DATA\260823_Footage        원본 영상  DJI_20260823135545_0039_D.MP4
//                       \260823_Proxy          프록시     .LRF → DJI_20260823135545_0039_D_Proxy.MP4
//                       \260823_Audio          오디오     .AAC
//                       \260823_Photo\jpg, dng 사진
//
//  - 촬영일: 파일명의 녹화 시작 시각(DJI_20260823135545_…). 복사해도 바뀌지 않음.
//    시각이 없는 옛 이름(DJI_0001)만 수정한 날짜를 씀
//  - LRF·AAC는 같은 폴더·같은 이름의 원본과 같은 날로
//  - 파일은 지우지 않고 넣은 폴더 안에서 옮기기만 함 → 되돌리기 가능
//  - 같은 이름이 이미 있으면 덮어쓰지 않고 건너뜀
//  - (옵션) 정리 후 날짜 폴더 이름 끝에 용량:  260823_DATA_61.2G
//    같은 날짜 폴더가 이미 있으면 거기에 합치고 용량을 갱신
//  - 날짜 폴더 이름의 DATA 자리는 화면에서 바꿀 수 있음 (기본 DATA):  260823_제주촬영_61.2G
//    같은 날짜라도 이름이 다르면 다른 폴더. 이름을 바꿔 정리한 폴더도 다시 훑지 않음
//  - (옵션) 정리 후 날짜 폴더를 복사한 폴더 밖(바로 위 폴더)으로 꺼냄:  새 폴더\260823_DATA → 새 폴더 옆의 260823_DATA
//    밖에 같은 이름이 있으면 꺼내지 않음. 꺼낸 뒤 복사한 폴더가 비면 지움. 되돌리기 가능
//  - 정리 후 옮긴 파일이 모두 제자리에 같은 크기로 있는지 확인
//  - 탐색기·Mac·NAS가 만드는 찌꺼기(Thumbs.db, desktop.ini, ._*, .DS_Store, @eaDir 등)는 정리 대상도 아니고
//    폴더를 남기는 이유도 아님 → 이것만 남은 폴더(DCIM 등)는 함께 정리
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DJISortTool
{
    enum Kind { Footage, Proxy, Audio, Jpg, Dng }

    class PlanItem
    {
        public string Source;
        public string Rel;     // 날짜 폴더 안의 위치 (260823_Footage\DJI_….MP4)
        public string Dest;    // 옮길 위치 (용량을 붙이기 전 폴더 이름 기준)
        public string Final;   // 정리가 끝난 뒤 실제 위치 (용량을 붙였으면 바뀐 폴더 이름 기준)
        public string Day;     // yyMMdd
        public Kind Kind;
        public long Size;
    }

    // 날짜 폴더 하나 (yymmdd_DATA 또는 이미 용량을 붙인 yymmdd_DATA_61.2G. DATA 자리는 화면에서 바꾼 이름일 수 있음)
    class DayFolder
    {
        public string Day;
        public string Label;           // 촬영일 뒤에 붙는 이름 (기본 DATA)
        public string Name;            // 지금 이름. 없으면 새로 만들 yymmdd_DATA
        public bool Existed;           // 정리 전부터 있던 폴더인지 (이번 파일을 합침)
        public long ExistingBytes;     // 정리 전부터 있던 용량
        public long PlannedBytes;      // 이번에 옮겨 넣을 용량 (같은 이름이라 건너뛸 파일 제외)
    }

    class ScanResult
    {
        public string Root;
        public string Label = Organizer.DefaultLabel;         // 날짜 폴더 이름의 DATA 자리 (Relabel로 바꿈)
        public string Error;                                  // 정리할 수 없는 폴더면 그 이유
        public List<PlanItem> Items = new List<PlanItem>();
        public Dictionary<string, DayFolder> Days = new Dictionary<string, DayFolder>();
        public List<string> NoProxy = new List<string>();     // LRF가 없는 원본 (알림용 번호)
        public List<string> Unhandled = new List<string>();   // 정리 규칙이 없는 DJI 파일 (그대로 둠)
        public int Conflicts;                                 // 같은 이름이 이미 있어 건너뛸 파일
    }

    class RunResult
    {
        public string Root;
        public List<PlanItem> Moved = new List<PlanItem>();
        public int Skipped, Failed;
        public List<string> Trashed = new List<string>();      // 휴지통으로 보낸 카드 관리 폴더 (MISC, DCIM\MISC)
        public List<string> Kept = new List<string>();         // 다른 파일이 섞여 있어 남겨둔 관리 폴더
        public Dictionary<string, string> KeptBecause = new Dictionary<string, string>();  // 남겨둔 폴더 → 이유가 된 파일 (예: MISC → 메모.txt)
        public List<string> TrashFailed = new List<string>();  // 휴지통으로 보내지 못한 관리 폴더 (탐색기가 열고 있음 등)
        public Dictionary<string, string> FinalNames = new Dictionary<string, string>();   // 날짜 → 최종 폴더 이름
        public Dictionary<string, string> FinalDirs = new Dictionary<string, string>();    // 날짜 → 최종 폴더 경로 (밖으로 꺼냈으면 복사한 폴더의 위 폴더 안)
        public List<KeyValuePair<string, string>> Renamed = new List<KeyValuePair<string, string>>();   // 바꾼 폴더 경로 (전, 후)
        public List<string> RenamedExisting = new List<string>();   // 정리 전부터 있던 폴더의 이름이 바뀐 것 ("전 → 후")
        public int RenameFailed;
        public List<string> Lifted = new List<string>();        // 복사한 폴더 밖으로 꺼낸 날짜 폴더
        public List<string> LiftBlocked = new List<string>();   // 밖에 같은 이름이 있어 꺼내지 않은 날짜 폴더
        public List<string> LiftFailed = new List<string>();    // 꺼내지 못한 날짜 폴더 (다른 프로그램이 사용 중 등)
        public bool RootRemoved;                                // 날짜 폴더를 꺼낸 뒤 비어서 지운 복사한 폴더
        public int Verified, VerifyFailed;                   // 정리 후 확인: 제자리에 같은 크기로 있는 파일 / 없거나 크기가 다른 파일
        public long VerifiedBytes, MovedBytes;
    }

    class UndoResult
    {
        public int Restored, Failed;
    }

    static class Organizer
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex NameTime   = new Regex(@"^DJI_(\d{14})", RegexOptions.IgnoreCase);
        static readonly Regex NameNumber = new Regex(@"^DJI_\d{14}_(\d{4})", RegexOptions.IgnoreCase);
        static readonly Regex DataDir    = new Regex(@"^(\d{6})_DATA(_\d+(\.\d+)?[MGT])?$", RegexOptions.IgnoreCase);
        // 이름을 바꾼 날짜 폴더(260823_제주촬영_61.2G)를 알아보는 데 씀: 그 안에 같은 촬영일의 하위 폴더(260823_Footage 등)가 있음
        static readonly Regex DayDir     = new Regex(@"^(\d{6})_.+$");
        static readonly Regex DaySub     = new Regex(@"^\d{6}_(Footage|Proxy|Audio|XML|Photo)$", RegexOptions.IgnoreCase);

        public const string DefaultLabel = "DATA";   // 날짜 폴더 이름: 촬영일_DATA
        public const int MaxLabel = 30;              // 바꾼 이름의 최대 글자 수 (경로가 너무 길어지지 않게)

        static readonly Dictionary<string, Kind> Kinds = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase) {
            { ".mp4", Kind.Footage }, { ".mov", Kind.Footage }, { ".lrf", Kind.Proxy }, { ".aac", Kind.Audio },
            { ".jpg", Kind.Jpg }, { ".jpeg", Kind.Jpg }, { ".dng", Kind.Dng } };

        // 카메라가 자기 화면에 보여주려고 만드는 썸네일 (정리 대상 아님)
        static readonly HashSet<string> ThumbExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".thm", ".scr" };

        // MISC(카드 관리 폴더)가 이 파일들로만 되어 있을 때만 휴지통으로 보냄
        static readonly HashSet<string> MiscExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".thm", ".scr", ".db", ".device", "" };

        // 탐색기·Mac·NAS가 알아서 만드는 찌꺼기. 정리 대상이 아니고, 이것 때문에 빈 폴더가 남지 않게 함께 지움
        //  Thumbs.db·desktop.ini(탐색기, 특히 NAS), .DS_Store·._사진이름(Mac에 꽂았던 카드), @eaDir(시놀로지)·.@__thumb(QNAP) 썸네일,
        //  .dropbox.device(Dropbox 카메라 업로드가 꽂은 카드에 남기는 표시)
        static readonly HashSet<string> JunkFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Thumbs.db", "ehthumbs.db", "ehthumbs_vista.db", "desktop.ini", ".DS_Store", ".localized", ".dropbox.device" };
        static readonly HashSet<string> JunkDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "@eaDir", ".@__thumb", ".Spotlight-V100", ".fseventsd", ".Trashes", ".TemporaryItems" };

        public static string SubFolder(Kind k)
        {
            switch (k) {
                case Kind.Footage: return "Footage";
                case Kind.Proxy:   return "Proxy";
                case Kind.Audio:   return "Audio";
                case Kind.Jpg:     return @"Photo\jpg";
                default:           return @"Photo\dng";
            }
        }

        // ── 미리보기 ──────────────────────────────────────────────
        // label: 날짜 폴더 이름의 DATA 자리에 넣을 이름. 비우면 DATA
        public static ScanResult Scan(string path, string label = null)
        {
            var r = new ScanResult { Label = CleanLabel(label) };
            DirectoryInfo dir;
            try { dir = new DirectoryInfo(path.Trim().Trim('"')); }
            catch (Exception) { r.Error = "폴더 경로를 읽을 수 없습니다."; return r; }
            if (!dir.Exists) { r.Error = "폴더를 찾을 수 없습니다."; return r; }

            r.Error = CheckLocation(dir);
            if (r.Error != null) return r;
            r.Root = dir.FullName.TrimEnd('\\');

            var all = Walk(dir).ToList();
            var dji = all.Where(f => f.Name.StartsWith("DJI_", StringComparison.OrdinalIgnoreCase)).ToList();
            if (dji.Count == 0) {
                // 소니 카드(M4ROOT·짝 XML)로 보이면 맞는 프로그램을 알려 줌
                bool sony = all.Any(f => f.FullName.IndexOf(@"\M4ROOT\", StringComparison.OrdinalIgnoreCase) >= 0 || f.Name.EndsWith("M01.XML", StringComparison.OrdinalIgnoreCase));
                r.Error = sony ? "소니 카메라 파일로 보입니다. DJI 타입 정리기는 DJI 카메라·드론 카드용입니다 (소니 파일은 SONY 타입 정리기로)."
                               : "DJI 파일(DJI_로 시작하는 파일)이 없습니다.\nDJI 카드에서 복사한 폴더인지 확인해 주세요. 이미 정리한 폴더일 수도 있습니다.";
                return r;
            }

            var known = new List<FileInfo>();
            foreach (var f in dji) {
                if (Kinds.ContainsKey(f.Extension)) known.Add(f);
                else if (!ThumbExt.Contains(f.Extension)) r.Unhandled.Add(f.FullName);
            }

            // 원본 촬영일. 같은 폴더·같은 이름의 LRF·AAC가 따라감
            var days = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in known) if (Kinds[f.Extension] == Kind.Footage) days[Key(f)] = ShotDay(f);

            var lrf = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in known) {
                Kind k = Kinds[f.Extension];
                string day;
                if (!days.TryGetValue(Key(f), out day)) day = ShotDay(f);
                string name = k == Kind.Proxy ? Path.GetFileNameWithoutExtension(f.Name) + "_Proxy.MP4" : f.Name;
                if (k == Kind.Proxy) lrf.Add(Key(f));
                r.Items.Add(new PlanItem { Source = f.FullName, Rel = Path.Combine(day + "_" + SubFolder(k), name), Day = day, Kind = k, Size = f.Length });
            }
            Relabel(r, r.Label);   // 날짜 폴더 이름과 옮길 위치

            // LRF를 만드는 카드인데 LRF가 없는 원본 (슬로모션·타임랩스 등에서는 안 생기는 것으로 보임)
            if (lrf.Count > 0) {
                foreach (var f in known.Where(x => Kinds[x.Extension] == Kind.Footage && !lrf.Contains(Key(x))).OrderBy(x => x.Name)) {
                    var m = NameNumber.Match(f.Name);
                    r.NoProxy.Add(m.Success ? m.Groups[1].Value : Path.GetFileNameWithoutExtension(f.Name));
                }
            }
            if (r.Items.Count == 0) r.Error = "정리할 수 있는 영상·사진이 없습니다.";
            return r;
        }

        // 날짜 폴더 이름(촬영일_이름)을 정하고 파일마다 옮길 위치를 계산
        // 화면에서 이름을 바꾸면 폴더를 다시 훑지 않고 이것만 다시 함 (정리를 시작한 뒤에는 부르지 않음: 옮길 위치가 바뀜)
        public static void Relabel(ScanResult r, string label)
        {
            r.Label = CleanLabel(label);
            r.Days.Clear();
            r.Conflicts = 0;
            if (r.Root == null) return;

            // 이미 있는 날짜 폴더 (전에 같은 이름으로 정리한 결과). 같은 날짜면 거기에 합침
            var own = new Regex(@"^(\d{6})_" + Regex.Escape(r.Label) + @"(_\d+(\.\d+)?[MGT])?$", RegexOptions.IgnoreCase);
            var existing = new Dictionary<string, string>();
            try {
                foreach (var d in new DirectoryInfo(r.Root).GetDirectories().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) {
                    var m = own.Match(d.Name);
                    if (m.Success && !existing.ContainsKey(m.Groups[1].Value)) existing[m.Groups[1].Value] = d.Name;
                }
            } catch (Exception) { }

            var dests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in r.Items) {
                DayFolder df;
                if (!r.Days.TryGetValue(it.Day, out df)) {
                    string name0;
                    df = existing.TryGetValue(it.Day, out name0)
                        ? new DayFolder { Day = it.Day, Label = r.Label, Name = name0, Existed = true, ExistingBytes = FolderBytes(Path.Combine(r.Root, name0)) }
                        : new DayFolder { Day = it.Day, Label = r.Label, Name = it.Day + "_" + r.Label };
                    r.Days[it.Day] = df;
                }
                it.Dest = Path.Combine(r.Root, df.Name, it.Rel);
                // 새로 만들 날짜 폴더에는 같은 이름이 있을 수 없으므로 파일을 묻지 않음 (이름을 칠 때마다 다시 계산해도 빠르게)
                if ((df.Existed && File.Exists(it.Dest)) || !dests.Add(it.Dest)) r.Conflicts++;
                else df.PlannedBytes += it.Size;
            }
        }

        // 날짜 폴더 이름에 넣을 수 있게 다듬음: 폴더 이름에 쓸 수 없는 글자(\ / : * ? " < > |)를 빼고, 앞뒤 공백과 끝의 점을 뗌. 비면 DATA
        public static string CleanLabel(string text)
        {
            var bad = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (char c in text ?? "") if (Array.IndexOf(bad, c) < 0) sb.Append(c);
            string s = sb.ToString().Trim();
            if (s.Length > MaxLabel) s = s.Substring(0, MaxLabel);
            if (s.Length > 0 && char.IsHighSurrogate(s[s.Length - 1])) s = s.Substring(0, s.Length - 1);   // 잘린 이모지 반쪽
            s = s.TrimEnd(' ', '.');   // Windows는 폴더 이름 끝의 공백·점을 떼어 버림 → 만든 이름과 달라지지 않게
            return s.Length == 0 ? DefaultLabel : s;
        }

        // 이미 정리한 날짜 폴더인지: yymmdd_DATA(용량 포함), 또는 이름을 바꾼 날짜 폴더 (안에 같은 촬영일의 yymmdd_Footage 등이 있음)
        static bool IsDayFolder(DirectoryInfo d)
        {
            if (DataDir.IsMatch(d.Name)) return true;
            var m = DayDir.Match(d.Name);
            if (!m.Success) return false;
            try { return d.GetDirectories(m.Groups[1].Value + "_*").Any(s => DaySub.IsMatch(s.Name)); }
            catch (Exception) { return false; }
        }

        // SD카드에서 바로 정리하면 복사본 없이 카드 파일을 옮기게 되므로 막음:
        // 드라이브 맨 위, 또는 맨 위에 DCIM이 있는 드라이브의 DCIM 안
        static string CheckLocation(DirectoryInfo dir)
        {
            string root = dir.Root.FullName;
            if (string.Equals(dir.FullName.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return "드라이브(SD카드) 맨 위에서는 정리하지 않습니다.\n카드 내용을 PC 폴더로 복사한 뒤 그 폴더를 넣어 주세요.";
            string dcim = Path.Combine(root, "DCIM");
            if (Directory.Exists(dcim) && IsUnder(dir.FullName, dcim))
                return "SD카드 안의 폴더로 보입니다.\n카드 내용을 PC 폴더로 복사한 뒤 그 폴더를 넣어 주세요.";
            return null;
        }

        // 하위 폴더까지 파일 나열. 이미 정리한 결과(yymmdd_DATA, 이름을 바꾼 날짜 폴더)·카드 관리 폴더(MISC)·찌꺼기는 건너뜀
        static IEnumerable<FileInfo> Walk(DirectoryInfo root)
        {
            var stack = new Stack<DirectoryInfo>();
            stack.Push(root);
            while (stack.Count > 0) {
                var d = stack.Pop();
                FileInfo[] files; DirectoryInfo[] subs;
                try { files = d.GetFiles(); subs = d.GetDirectories(); }
                catch (Exception) { continue; }   // 권한 없는 폴더는 건너뜀
                foreach (var f in files) if (!IsJunkFile(f.Name)) yield return f;
                foreach (var s in subs) {
                    if (s.Name.Equals("MISC", StringComparison.OrdinalIgnoreCase) || JunkDirs.Contains(s.Name) || IsDayFolder(s)) continue;
                    stack.Push(s);
                }
            }
        }

        static bool IsJunkFile(string name) { return JunkFiles.Contains(name) || name.StartsWith("._", StringComparison.Ordinal); }

        // 찌꺼기 파일이거나 찌꺼기 폴더(@eaDir 등) 안의 파일인지 (root 아래 경로만 봄)
        static bool IsJunk(string file, string root)
        {
            if (IsJunkFile(Path.GetFileName(file))) return true;
            for (string d = Path.GetDirectoryName(file); d != null && d.Length > root.TrimEnd('\\').Length; d = Path.GetDirectoryName(d))
                if (JunkDirs.Contains(Path.GetFileName(d))) return true;
            return false;
        }

        static string ShotDay(FileInfo f)
        {
            var m = NameTime.Match(f.Name);
            DateTime d;
            if (!(m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMddHHmmss", Inv, DateTimeStyles.None, out d)))
                d = f.LastWriteTime;
            return d.ToString("yyMMdd", Inv);
        }

        static string Key(FileInfo f) { return Path.Combine(f.DirectoryName, Path.GetFileNameWithoutExtension(f.Name)); }

        static bool IsUnder(string path, string parent)
        {
            return (path.TrimEnd('\\') + "\\").StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // ── 정리 ──────────────────────────────────────────────────
        public static RunResult Run(ScanResult scan, bool trashMisc, bool addSize, bool liftOut, IProgress<int> progress)
        {
            var r = new RunResult { Root = scan.Root };
            var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            foreach (var it in scan.Items) {
                if (progress != null) progress.Report(++i);
                if (File.Exists(it.Dest)) { r.Skipped++; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(it.Dest));
                if (TryMove(it.Source, it.Dest)) { r.Moved.Add(it); r.MovedBytes += it.Size; emptied.Add(Path.GetDirectoryName(it.Source)); }
                else {
                    r.Failed++;
                    RemoveEmptyUp(Path.GetDirectoryName(it.Dest), scan.Root);   // 하나도 못 옮긴 날짜면 방금 만든 빈 yymmdd_DATA를 남기지 않음
                }
            }

            // 카드 관리 폴더(MISC). 썸네일·목록뿐이면 휴지통으로, 다른 파일이 섞여 있으면 남기고 그 파일을 이유로 알림
            // 찌꺼기만 있는 MISC(.dropbox.device 등)는 휴지통을 거치지 않고 지움
            if (trashMisc) {
                var send = new List<string>();
                foreach (var misc in FindMisc(scan.Root)) {
                    string name = misc.Substring(scan.Root.Length + 1);
                    if (RemoveHollow(misc, scan.Root)) { emptied.Add(Path.GetDirectoryName(misc)); continue; }
                    string blocker = MiscBlocker(misc, scan.Root);
                    if (blocker == null) send.Add(misc);
                    else { r.Kept.Add(name); r.KeptBecause[name] = blocker.Substring(misc.Length + 1); }
                }
                TrashAll(send);
                foreach (var misc in send) {
                    string name = misc.Substring(scan.Root.Length + 1);
                    if (!Directory.Exists(misc)) { r.Trashed.Add(name); emptied.Add(Path.GetDirectoryName(misc)); }
                    else r.TrashFailed.Add(name);
                }
            }

            // 파일을 옮겨서 비게 된 폴더만 정리 (원래 비어 있던 폴더는 건드리지 않음)
            foreach (var d in emptied.OrderByDescending(x => x.Length)) RemoveEmptyUp(d, scan.Root);

            // 날짜 폴더 이름 끝에 용량 · 복사한 폴더 밖으로 꺼내기 (이번에 파일을 넣은 폴더만. 둘 다 하면 한 번에 옮김)
            string outside = liftOut ? Path.GetDirectoryName(scan.Root) : null;
            foreach (var df in scan.Days.Values.OrderBy(d => d.Day)) {
                string from = Path.Combine(scan.Root, df.Name);
                r.FinalNames[df.Day] = df.Name;
                r.FinalDirs[df.Day] = from;
                if (!r.Moved.Any(x => x.Day == df.Day)) continue;
                string name = addSize ? SizedName(df.Day, df.Label, FolderBytes(from)) : df.Name;
                string to = Path.Combine(scan.Root, name);
                bool rename = !name.Equals(df.Name, StringComparison.OrdinalIgnoreCase), lifted = false, blocked = false;
                if (outside != null) {
                    // 밖에 같은 이름이 있으면 꺼내지 않음 (덮어쓰지도 합치지도 않음)
                    string up = Path.Combine(outside, name);
                    blocked = Directory.Exists(up) || File.Exists(up);
                    if (!blocked && TryRenameDir(from, up)) { to = up; lifted = true; }
                }
                // 꺼내지 못했으면 제자리에서 이름만
                if (!lifted && rename && (Directory.Exists(to) || !TryRenameDir(from, to))) { r.RenameFailed++; rename = false; }
                if (lifted || rename) {
                    r.Renamed.Add(new KeyValuePair<string, string>(from, to));
                    r.FinalNames[df.Day] = name;
                    r.FinalDirs[df.Day] = to;
                    if (rename && df.Existed) r.RenamedExisting.Add(df.Name + " → " + name);
                }
                if (lifted) r.Lifted.Add(name);
                else if (blocked) r.LiftBlocked.Add(r.FinalNames[df.Day]);
                else if (outside != null) r.LiftFailed.Add(r.FinalNames[df.Day]);
            }

            // 날짜 폴더를 꺼낸 뒤 복사한 폴더가 비었으면 지움 (찌꺼기만 남은 경우 포함. 다른 파일·폴더가 있으면 남김)
            if (r.Lifted.Count > 0) {
                // 이 프로그램이 복사한 폴더를 현재 폴더로 잡고 있으면 지울 수 없음 (폴더 바탕에서 우클릭으로 연 경우)
                try { if (IsUnder(Environment.CurrentDirectory, scan.Root)) Environment.CurrentDirectory = Path.GetTempPath(); } catch (Exception) { }
                r.RootRemoved = RemoveIfEmpty(scan.Root, scan.Root);
            }

            // 확인: 옮긴 파일이 모두 제자리에 같은 크기로 있는지
            foreach (var it in r.Moved) {
                string oldDir = Path.Combine(scan.Root, scan.Days[it.Day].Name);
                it.Final = Path.Combine(r.FinalDirs[it.Day], it.Dest.Substring(oldDir.Length + 1));
                var fi = new FileInfo(it.Final);
                if (fi.Exists && fi.Length == it.Size) { r.Verified++; r.VerifiedBytes += it.Size; }
                else r.VerifyFailed++;
            }
            WriteLog(r);
            NotifyExplorer(scan.Root, r.Renamed);
            return r;
        }

        // 폴더 안 모든 파일 용량 합계 (내용은 읽지 않음)
        static long FolderBytes(string dir)
        {
            try { return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
            catch (Exception) { return 0; }
        }

        public static string SizedName(string day, string label, long bytes) { return day + "_" + label + "_" + FormatSize(bytes); }

        // 미리보기에서 보여줄 최종 폴더 이름
        public static string PreviewName(DayFolder df, bool addSize)
        {
            return addSize ? SizedName(df.Day, df.Label, df.ExistingBytes + df.PlannedBytes) : df.Name;
        }

        // 탐색기 속성 창과 같은 1024 기준, 소수점 1자리 내림:  2.19G → 2.1G, 1GB 미만은 850M, 1TB 이상은 T
        public static string FormatSize(long bytes)
        {
            const decimal MB = 1024m * 1024, GB = MB * 1024, TB = GB * 1024;
            if (bytes >= TB) return (Math.Floor(bytes * 10m / TB) / 10).ToString("0.#", Inv) + "T";
            if (bytes >= GB) return (Math.Floor(bytes * 10m / GB) / 10).ToString("0.#", Inv) + "G";
            return Math.Max(1m, Math.Floor(bytes / MB)).ToString("0", Inv) + "M";
        }

        // 탐색기 창·동기화 프로그램이 폴더를 잠깐 잡고 있는 경우가 많아 몇 번 재시도
        static bool TryRenameDir(string from, string to)
        {
            for (int i = 0; i < 5; i++) {
                try { Directory.Move(from, to); return true; }
                catch (Exception) { Thread.Sleep(700); }
            }
            return false;
        }

        // 탐색기 미리보기·동기화 프로그램이 잠깐 잡고 있는 경우가 있어 몇 번 재시도
        static bool TryMove(string from, string to)
        {
            for (int i = 0; i < 3; i++) {
                try { File.Move(from, to); return true; }
                catch (FileNotFoundException) { return false; }
                catch (DirectoryNotFoundException) { return false; }
                catch (Exception) { Thread.Sleep(500); }
            }
            return false;
        }

        // 카드 관리 폴더: 넣은 폴더 바로 안이나 그 안 DCIM 바로 안의 MISC (DCIM을 넣었으면 첫 번째가 DCIM\MISC)
        static List<string> FindMisc(string root)
        {
            return new[] { Path.Combine(root, "MISC"), Path.Combine(root, "DCIM", "MISC") }
                   .Where(Directory.Exists).ToList();
        }

        // 카드 관리 파일(썸네일·목록)과 찌꺼기로만 되어 있으면 null, 남겨야 할 파일이 있으면 그 경로 (결과 화면에 이유로 보여 줌)
        static string MiscBlocker(string dir, string root)
        {
            try {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    if (!MiscExt.Contains(Path.GetExtension(f)) && !IsJunk(f, root)) return f;
                return null;
            } catch (Exception) { return Path.Combine(dir, "?"); }
        }

        // 찌꺼기 말고는 파일이 하나도 없는 폴더면 찌꺼기를 지우고 폴더째 없앰. 없앴으면 true
        // 폴더는 비어 있을 때만 지워지는 방식으로 아래부터 하나씩 → 그 사이 생긴 파일이 있어도 지우지 않음
        static bool RemoveHollow(string dir, string root)
        {
            try {
                if (Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any(f => !IsJunk(f, root))) return false;
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) DeleteJunk(f);
                foreach (var d in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length)) Directory.Delete(d);
                Directory.Delete(dir);
            } catch (Exception) { }
            return !Directory.Exists(dir);
        }

        static void DeleteJunk(string file)
        {
            File.SetAttributes(file, FileAttributes.Normal);   // Thumbs.db·desktop.ini는 숨김·시스템 파일
            File.Delete(file);
        }

        // 파일을 옮겨서 비게 된 폴더를 위로 올라가며 지움. 찌꺼기만 남은 폴더도 빈 폴더로 봄 (DCIM\DJI_001의 Thumbs.db 등)
        static void RemoveEmptyUp(string dir, string root)
        {
            while (!string.IsNullOrEmpty(dir) && IsUnder(dir, root) && !dir.TrimEnd('\\').Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
                if (Directory.Exists(dir) && !RemoveIfEmpty(dir, root)) return;
                dir = Path.GetDirectoryName(dir);
            }
        }

        // 비었거나 찌꺼기만 남은 폴더면 지움. 지웠으면 true (다른 파일·폴더가 하나라도 있으면 그대로 둠)
        static bool RemoveIfEmpty(string dir, string root)
        {
            try {
                var entries = new DirectoryInfo(dir).GetFileSystemInfos();
                if (!entries.All(e => e is FileInfo ? IsJunkFile(e.Name) : JunkDirs.Contains(e.Name))) return false;
                foreach (var e in entries) {
                    if (e is FileInfo) DeleteJunk(e.FullName);
                    else if (!RemoveHollow(e.FullName, root)) return false;
                }
                Directory.Delete(dir);
                return true;
            } catch (Exception) { return false; }
        }

        // ── 되돌리기 ──────────────────────────────────────────────
        // 휴지통으로 보낸 카드 관리 폴더(MISC)는 되돌리지 않음 (화면에서 미리 알림)
        public static UndoResult Undo(RunResult run)
        {
            var u = new UndoResult();
            var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string outside = Path.GetDirectoryName(run.Root);
            // 날짜 폴더를 꺼내면서 지운 복사한 폴더를 다시 만듦 (날짜 폴더가 돌아올 자리)
            if (run.RootRemoved) try { Directory.CreateDirectory(run.Root); } catch (Exception) { }
            // 밖으로 꺼낸 폴더·용량을 붙인 폴더 이름부터 원래대로
            for (int i = run.Renamed.Count - 1; i >= 0; i--) TryRenameDir(run.Renamed[i].Value, run.Renamed[i].Key);
            for (int i = run.Moved.Count - 1; i >= 0; i--) {
                var m = run.Moved[i];
                // 폴더 이름을 되돌리지 못했으면 바뀐 이름 쪽에서 찾음
                string at = File.Exists(m.Dest) ? m.Dest : (m.Final != null && File.Exists(m.Final) ? m.Final : null);
                try {
                    if (at != null && !File.Exists(m.Source)) {
                        Directory.CreateDirectory(Path.GetDirectoryName(m.Source));
                        File.Move(at, m.Source);
                        u.Restored++;
                        emptied.Add(Path.GetDirectoryName(at));
                    } else u.Failed++;
                } catch (Exception) { u.Failed++; }
            }
            // 꺼낸 폴더를 제자리로 되돌리지 못했으면 파일은 밖에서 돌아옴 → 비게 된 밖의 날짜 폴더도 정리
            foreach (var d in emptied.OrderByDescending(x => x.Length)) RemoveEmptyUp(d, IsUnder(d, run.Root) ? run.Root : outside);
            NotifyExplorer(run.Root, run.Renamed.Select(p => new KeyValuePair<string, string>(p.Value, p.Key)));
            return u;
        }

        // 옮긴 기록 (프로그램을 닫은 뒤에도 원래 위치를 알 수 있게)
        //  %LOCALAPPDATA%\DJISortTool\logs\yyyyMMdd_HHmmss.txt  "원래 위치<TAB>옮긴 위치"
        // 테스트에서는 임시 폴더로 바꿔 끼움 (실제 기록 폴더에 테스트 기록이 쌓이지 않게)
        internal static string LogDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DJISortTool", "logs");

        static void WriteLog(RunResult r)
        {
            if (r.Moved.Count == 0) return;
            try {
                Directory.CreateDirectory(LogDir);
                var sb = new StringBuilder();
                foreach (var m in r.Moved) sb.Append(m.Source).Append('\t').Append(m.Final ?? m.Dest).Append("\r\n");
                File.WriteAllText(Path.Combine(LogDir, DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv) + ".txt"), sb.ToString(), new UTF8Encoding(true));
            } catch (Exception) { }
        }

        // ── 휴지통 ────────────────────────────────────────────────
        // 테스트에서는 실제 휴지통 대신 다른 동작으로 바꿔 끼움. 반환: 휴지통으로 간 개수
        internal static Func<IList<string>, int> Recycler = Recycle;

        // 한 번에 보내고, 남은 것(탐색기·백신이 잠깐 잡고 있던 것 등)은 잠시 뒤 하나씩 다시
        static void TrashAll(List<string> paths)
        {
            if (paths.Count == 0) return;
            Recycler(paths);
            for (int i = 0; i < 3; i++) {
                var left = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
                if (left.Count == 0) return;
                Thread.Sleep(700);
                foreach (var p in left) Recycler(new[] { p });
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern void SHChangeNotify(int eventId, uint flags, string item1, string item2);

        // 탐색기 창이 이미 지운 폴더(DCIM 등)나 이름을 바꾸기 전 폴더(260823_DATA)를 계속 보여 주지 않게 새로 고침 알림
        static void NotifyExplorer(string root, IEnumerable<KeyValuePair<string, string>> renamed)
        {
            try {
                foreach (var p in renamed) SHChangeNotify(0x00020000, 0x0005, p.Key, p.Value);   // SHCNE_RENAMEFOLDER, SHCNF_PATHW
                SHChangeNotify(0x00001000, 0x3005, root, null);                                 // SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSHNOWAIT
                string outside = Path.GetDirectoryName(root);                                   // 날짜 폴더를 꺼냈거나 복사한 폴더를 지웠으면 위 폴더도
                if (outside != null && renamed.Any(p => !IsUnder(p.Key, root) || !IsUnder(p.Value, root))) SHChangeNotify(0x00001000, 0x3005, outside, null);
            } catch (Exception) { }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo;
            public ushort fFlags; public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        // 여러 개를 한 번에. 휴지통이 없는 위치(NAS 등)라 영구 삭제가 되는 경우엔 Windows가 경고를 먼저 띄움
        static int Recycle(IList<string> paths)
        {
            var op = new SHFILEOPSTRUCT {
                wFunc  = 3,                                        // FO_DELETE
                pFrom  = string.Join("\0", paths) + "\0\0",
                fFlags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000        // 휴지통, 확인 생략, 진행창 없음, 오류창 없음, 영구삭제 경고
            };
            SHFileOperation(ref op);
            return paths.Count(p => !File.Exists(p) && !Directory.Exists(p));
        }
    }
}
