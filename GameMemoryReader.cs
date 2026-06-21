using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Timers;

namespace CSharpAppLauncher
{
    /// <summary>
    /// Per-bot scan state for hybrid targeted + full scan optimization.
    /// </summary>
    public class BotScanState
    {
        public int LastPid;
        public IntPtr CachedAddress = IntPtr.Zero;
        public int CachedRegionSize;
        public int LastVit;
        public int LastGold;
        public DateTime LastSeen = DateTime.MinValue;
        public string LastLauncherTitle = "";
        public int FullScanCounter;
        // FD Crew data cache
        public IntPtr CrewDataAddr = IntPtr.Zero;
        public int CrewDataSize;
        public IntPtr CastleDataAddr = IntPtr.Zero;
        public int CastleDataSize;
        public int CachedRole;       // 1=DEF, 2=ATK
        public bool CachedLocked;    // true if role_limit_at set
    }

    /// <summary>
    /// Bot state derived from launcher window title.
    /// </summary>
    public enum BotState
    {
        Unknown,
        Idle,
        Opening,
        Village,
        Battle,
        Paused
    }

    /// <summary>
    /// Result of scanning crew char data from Ninja Sage RAM.
    /// </summary>
    public class CrewCharResult
    {
        public int Role;           // 1=DEFENDER, 2=ATTACKER
        public string RoleLimitAt = ""; // "" or "HH:MM:SS"
        public int Damage;
        public int Stamina;
        public bool Found;
    }

    /// <summary>
    /// Defender character info (HP 0-250).
    /// </summary>
    public class DefenderInfo
    {
        public string Name = "";
        public int Hp;
    }

    /// <summary>
    /// Castle data from crew battle memory.
    /// </summary>
    public class CastleScanResult
    {
        public string CastleName = "";
        public string OwnerName = "";
        public double DefenderHp;
        public double WallHp;
        public List<DefenderInfo> Defenders = new();
        public bool Found;
    }

    public partial class GameMemoryReader
    {
        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out int lpNumberOfBytesRead);

        [DllImport("kernel32.dll")]
        private static extern bool VirtualQueryEx(IntPtr hProcess, IntPtr lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, int dwLength);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        private const uint PROCESS_VM_READ = 0x0010;
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint MEM_COMMIT = 0x1000;
        private const uint PAGE_READABLE = 0x04;

        // ── Level 1 Upgrade: compile-time regex, zero startup overhead ──
        [GeneratedRegex(@"(?:material_\d+:\d+,){5,}")]
        private static partial Regex MaterialPattern();

        /// <summary>
        /// Parse material_939 and material_941 from a raw material block text.
        /// </summary>
        private static (int vit, int gold) ParseMaterials(string block)
        {
            int vit = 0, gold = 0;
            string[] items = block.TrimEnd(',').Split(',');
            foreach (string item in items)
            {
                var parts = item.Split(':');
                if (parts.Length == 2 && parts[0].StartsWith("material_"))
                {
                    string id = parts[0].Substring(9);
                    if (int.TryParse(parts[1], out int count))
                    {
                        if (id == "939") vit = count;
                        else if (id == "941") gold = count;
                    }
                }
            }
            return (vit, gold);
        }

        /// <summary>
        /// Scan a buffer for materials using full-string regex (original approach).
        /// Level 1: uses GeneratedRegex (pre-compiled at build time).
        /// Returns (vitality, golden, foundAny).
        /// </summary>
        private static (int vit, int gold, bool found) ScanBufferForMaterials(byte[] buffer, int bytesRead)
        {
            string data = Encoding.ASCII.GetString(buffer, 0, bytesRead);
            var matches = MaterialPattern().Matches(data);
            int vit = 0, gold = 0;
            bool found = false;

            foreach (Match match in matches)
            {
                var (v, g) = ParseMaterials(match.Value);
                if (v > 0) vit = v;
                if (g > 0) gold = g;
                found = true;
            }

            return (vit, gold, found);
        }

        /// <summary>
        /// Full scan — walk all memory regions of a Ninja Sage process.
        /// Level 1: ArrayPool buffer, GeneratedRegex. Identical behaviour to original.
        /// </summary>
        public static (int vitality, int golden, IntPtr cachedAddr, int cachedSize) ScanMaterialsWithAddress(int pid)
        {
            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero)
                return (0, 0, IntPtr.Zero, 0);

            byte[]? rentedBuffer = null;
            try
            {
                const int bufferSize = 1024 * 1024; // 1 MB — matches original behaviour
                rentedBuffer = ArrayPool<byte>.Shared.Rent(bufferSize);
                IntPtr address = (IntPtr)0x10000;
                int vitality = 0, golden = 0;
                IntPtr bestAddr = IntPtr.Zero;
                int bestSize = 0;
                var regex = MaterialPattern(); // single instance for the whole scan

                while ((long)address < 0x7FFFFFFF)
                {
                    if (!VirtualQueryEx(handle, address, out MEMORY_BASIC_INFORMATION mbi,
                                        Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()))
                        break;

                    if (mbi.State == MEM_COMMIT && (mbi.Protect & PAGE_READABLE) != 0)
                    {
                        int regionSize = (int)(long)mbi.RegionSize;
                        int readSize = Math.Min(regionSize, bufferSize);

                        if (ReadProcessMemory(handle, mbi.BaseAddress, rentedBuffer, readSize,
                                             out int bytesRead) && bytesRead > 0)
                        {
                            // Full-string scan — identical logic to original, just faster regex
                            string data = Encoding.ASCII.GetString(rentedBuffer, 0, bytesRead);
                            var matches = regex.Matches(data);
                            foreach (Match match in matches)
                            {
                                var (v, g) = ParseMaterials(match.Value);
                                if (v > 0) vitality = v;
                                if (g > 0) golden = g;

                                // Cache the LAST valid region (values we actually return)
                                bestAddr = mbi.BaseAddress;
                                bestSize = regionSize;
                            }
                        }
                    }

                    address = (IntPtr)((long)mbi.BaseAddress + (long)mbi.RegionSize);
                }

                return (vitality, golden, bestAddr, bestSize);
            }
            finally
            {
                if (rentedBuffer != null)
                    ArrayPool<byte>.Shared.Return(rentedBuffer);
                CloseHandle(handle);
            }
        }

        /// <summary>
        /// Original full scan (backward compatible).
        /// </summary>
        public static (int vitality, int golden) ScanMaterials(int pid)
        {
            var (v, g, _, _) = ScanMaterialsWithAddress(pid);
            return (v, g);
        }

        /// <summary>
        /// Targeted scan — read only one cached memory region.
        /// Level 1: ArrayPool + GeneratedRegex. ~1-2ms.
        /// </summary>
        public static (int vitality, int golden, bool success) ScanMaterialsFast(int pid, IntPtr address, int size)
        {
            if (address == IntPtr.Zero || size <= 0)
                return (-1, -1, false);

            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero)
                return (-1, -1, false);

            byte[]? rentedBuffer = null;
            try
            {
                int readSize = Math.Min(size, 1024 * 1024); // 1 MB max for targeted
                rentedBuffer = ArrayPool<byte>.Shared.Rent(readSize);

                if (ReadProcessMemory(handle, address, rentedBuffer, readSize, out int bytesRead) && bytesRead > 0)
                {
                    var (v, g, found) = ScanBufferForMaterials(rentedBuffer, bytesRead);
                    if (found)
                        return (v, g, true);
                }
                return (0, 0, false);
            }
            catch
            {
                return (-1, -1, false);
            }
            finally
            {
                if (rentedBuffer != null)
                    ArrayPool<byte>.Shared.Return(rentedBuffer);
                CloseHandle(handle);
            }
        }

        /// <summary>
        /// Read launcher window title to determine bot state.
        /// </summary>
        public static string GetLauncherTitle(string launcherDirPath)
        {
            try
            {
                var launcherSearcher = new System.Management.ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name LIKE '%CMMhero%'");
                foreach (var obj in launcherSearcher.Get())
                {
                    string cmd = obj["CommandLine"]?.ToString() ?? "";
                    cmd = cmd.Trim('"');
                    string? dir = Path.GetDirectoryName(cmd);
                    if (!string.IsNullOrEmpty(dir) &&
                        dir.Replace("/", "\\").TrimEnd('\\').ToLower() ==
                        launcherDirPath.Replace("/", "\\").TrimEnd('\\').ToLower())
                    {
                        int pid = Convert.ToInt32(obj["ProcessId"]);
                        try
                        {
                            using var proc = Process.GetProcessById(pid);
                            return proc.MainWindowTitle ?? "";
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return "";
        }

        /// <summary>
        /// Parse bot state from launcher window title.
        /// </summary>
        public static BotState ParseBotState(string launcherTitle)
        {
            if (string.IsNullOrEmpty(launcherTitle)) return BotState.Unknown;

            string t = launcherTitle.ToLower();
            if (t.Contains("paused")) return BotState.Paused;
            if (t.Contains("idle")) return BotState.Idle;
            if (t.Contains("opening")) return BotState.Opening;
            if (t.Contains("battle")) return BotState.Battle;
            if (t.Contains("village")) return BotState.Village;
            if (t.Contains("crew")) return BotState.Battle;
            return BotState.Unknown;
        }

        /// <summary>
        /// Get process tree: launcher (CMMheroPatcher / CMMhero NS Bot) -> Ninja Sage mapping.
        /// </summary>
        public static Dictionary<string, int> GetNinjaSageMap()
        {
            var result = new Dictionary<string, int>();

            try
            {
                var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT ProcessId, ParentProcessId, CommandLine FROM Win32_Process WHERE Name = 'Ninja Sage.exe'");

                var nsPids = new List<(int pid, int parentPid)>();
                foreach (var obj in searcher.Get())
                {
                    int pid = Convert.ToInt32(obj["ProcessId"]);
                    int parentPid = Convert.ToInt32(obj["ParentProcessId"]);
                    nsPids.Add((pid, parentPid));
                }

                if (nsPids.Count == 0)
                    return result;

                var launcherSearcher = new System.Management.ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name LIKE '%CMMhero%'");

                var launcherPaths = new Dictionary<int, string>();
                foreach (var obj in launcherSearcher.Get())
                {
                    int pid = Convert.ToInt32(obj["ProcessId"]);
                    string cmd = obj["CommandLine"]?.ToString() ?? "";
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        cmd = cmd.Trim('"');
                        string? dir = Path.GetDirectoryName(cmd);
                        if (!string.IsNullOrEmpty(dir)) launcherPaths[pid] = dir;
                    }
                }

                foreach (var (nsPid, parentPid) in nsPids)
                {
                    if (launcherPaths.TryGetValue(parentPid, out string? launcherDir))
                    {
                        result[launcherDir.Replace("/", "\\").TrimEnd('\\')] = nsPid;
                    }
                }

                // Fallback: walk up the process tree
                if (result.Count < nsPids.Count)
                {
                    var allProcs = new System.Management.ManagementObjectSearcher(
                        "SELECT ProcessId, ParentProcessId, CommandLine, Name FROM Win32_Process");

                    var procTree = new Dictionary<int, (int parentPid, string name, string cmd)>();
                    foreach (var obj in allProcs.Get())
                    {
                        int pid = Convert.ToInt32(obj["ProcessId"]);
                        int parentPid = Convert.ToInt32(obj["ParentProcessId"]);
                        string name = obj["Name"]?.ToString() ?? "";
                        string cmd = obj["CommandLine"]?.ToString() ?? "";
                        procTree[pid] = (parentPid, name, cmd);
                    }

                    foreach (var (nsPid, _) in nsPids)
                    {
                        if (result.ContainsValue(nsPid)) continue;

                        int currentPid = nsPid;
                        int maxDepth = 10;
                        while (maxDepth-- > 0 && currentPid > 0)
                        {
                            if (procTree.TryGetValue(currentPid, out var info))
                            {
                                if (info.name.ToLower().Contains("cmmhero") || info.cmd.ToLower().Contains("cmmhero"))
                                {
                                    string launcherCmd = info.cmd.Trim('"');
                                    string? dir = Path.GetDirectoryName(launcherCmd);
                                    if (!string.IsNullOrEmpty(dir))
                                    {
                                        result[dir.Replace("/", "\\").TrimEnd('\\')] = nsPid;
                                    }
                                    break;
                                }
                                currentPid = info.parentPid;
                            }
                            else break;
                        }
                    }
                }
            }
            catch { }

            return result;
        }

        /// <summary>
        /// Get all Ninja Sage PIDs (without mapping)
        /// </summary>
        public static List<int> GetAllNinjaSagePids()
        {
            var pids = new List<int>();
            try
            {
                var processes = Process.GetProcessesByName("Ninja Sage");
                foreach (var p in processes)
                {
                    pids.Add(p.Id);
                    p.Dispose();
                }
            }
            catch { }
            return pids;
        }

        // ══════════════════════════════════════════════════════════════
        // FD CREW STATUS — scan crew battle data from RAM
        // ══════════════════════════════════════════════════════════════

        /// <summary>
        /// Full scan for crew char data. Returns (result, cachedAddress, cachedSize).
        /// </summary>
        public static (CrewCharResult result, IntPtr addr, int size) ScanCrewCharDataWithAddress(int pid)
        {
            var result = new CrewCharResult();
            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return (result, IntPtr.Zero, 0);

            byte[]? rentedBuffer = null;
            try
            {
                const int bufferSize = 1024 * 1024;
                rentedBuffer = ArrayPool<byte>.Shared.Rent(bufferSize);
                IntPtr address = (IntPtr)0x10000;

                while ((long)address < 0x7FFFFFFF)
                {
                    if (!VirtualQueryEx(handle, address, out MEMORY_BASIC_INFORMATION mbi,
                                        Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()))
                        break;

                    if (mbi.State == MEM_COMMIT && (mbi.Protect & PAGE_READABLE) != 0)
                    {
                        int readSize = Math.Min((int)(long)mbi.RegionSize, bufferSize);
                        if (ReadProcessMemory(handle, mbi.BaseAddress, rentedBuffer, readSize,
                                             out int bytesRead) && bytesRead > 0)
                        {
                            string data = Encoding.ASCII.GetString(rentedBuffer, 0, bytesRead);
                            int idx = data.IndexOf("\"crew_id\":");
                            if (idx >= 0)
                            {
                                string block = data.Substring(Math.Max(0, idx - 3), Math.Min(400, data.Length - Math.Max(0, idx - 3)));
                                ParseCrewBlock(block, result);
                                result.Found = true;
                                return (result, mbi.BaseAddress, (int)(long)mbi.RegionSize);
                            }
                        }
                    }
                    address = (IntPtr)((long)mbi.BaseAddress + (long)mbi.RegionSize);
                }
            }
            finally
            {
                if (rentedBuffer != null) ArrayPool<byte>.Shared.Return(rentedBuffer);
                CloseHandle(handle);
            }
            return (result, IntPtr.Zero, 0);
        }

        /// <summary>
        /// Targeted scan — read only cached region. ~1-2ms.
        /// </summary>
        public static CrewCharResult ScanCrewCharDataFast(int pid, IntPtr address, int size)
        {
            var result = new CrewCharResult();
            if (address == IntPtr.Zero || size <= 0) return result;

            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return result;

            byte[]? rentedBuffer = null;
            try
            {
                int readSize = Math.Min(size, 1024 * 1024);
                rentedBuffer = ArrayPool<byte>.Shared.Rent(readSize);
                if (ReadProcessMemory(handle, address, rentedBuffer, readSize, out int bytesRead) && bytesRead > 0)
                {
                    string data = Encoding.ASCII.GetString(rentedBuffer, 0, bytesRead);
                    int idx = data.IndexOf("\"crew_id\":");
                    if (idx >= 0)
                    {
                        string block = data.Substring(Math.Max(0, idx - 3), Math.Min(400, data.Length - Math.Max(0, idx - 3)));
                        ParseCrewBlock(block, result);
                        result.Found = true;
                    }
                }
            }
            finally
            {
                if (rentedBuffer != null) ArrayPool<byte>.Shared.Return(rentedBuffer);
                CloseHandle(handle);
            }
            return result;
        }

        private static void ParseCrewBlock(string block, CrewCharResult result)
        {
            var roleMatch = Regex.Match(block, "\"role\":(\\d)");
            if (roleMatch.Success) result.Role = int.Parse(roleMatch.Groups[1].Value);

            var lockMatch = Regex.Match(block, "\"role_limit_at\":\"([^\"]*)\"");
            if (lockMatch.Success) result.RoleLimitAt = lockMatch.Groups[1].Value;

            var dmgMatch = Regex.Match(block, "\"damage\":(\\d+)");
            if (dmgMatch.Success) result.Damage = int.Parse(dmgMatch.Groups[1].Value);

            var stamMatch = Regex.Match(block, "\"stamina\":(\\d+)");
            if (stamMatch.Success) result.Stamina = int.Parse(stamMatch.Groups[1].Value);
        }

        /// <summary>
        /// Full scan for castle data. Returns (result, cachedAddress, cachedSize).
        /// </summary>
        public static (CastleScanResult result, IntPtr addr, int size) ScanCastleDefendersWithAddress(int pid)
        {
            var result = new CastleScanResult();
            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return (result, IntPtr.Zero, 0);

            byte[]? rentedBuffer = null;
            try
            {
                const int bufferSize = 1024 * 1024;
                rentedBuffer = ArrayPool<byte>.Shared.Rent(bufferSize);
                IntPtr address = (IntPtr)0x10000;

                while ((long)address < 0x7FFFFFFF)
                {
                    if (!VirtualQueryEx(handle, address, out MEMORY_BASIC_INFORMATION mbi,
                                        Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()))
                        break;

                    if (mbi.State == MEM_COMMIT && (mbi.Protect & PAGE_READABLE) != 0)
                    {
                        int readSize = Math.Min((int)(long)mbi.RegionSize, bufferSize);
                        if (ReadProcessMemory(handle, mbi.BaseAddress, rentedBuffer, readSize,
                                             out int bytesRead) && bytesRead > 0)
                        {
                            string data = Encoding.ASCII.GetString(rentedBuffer, 0, bytesRead);
                            int defIdx = data.IndexOf("\"defenders\":[");
                            if (defIdx >= 0)
                            {
                                ParseCastleBlock(data, defIdx, result);
                                result.Found = true;
                                return (result, mbi.BaseAddress, (int)(long)mbi.RegionSize);
                            }
                        }
                    }
                    address = (IntPtr)((long)mbi.BaseAddress + (long)mbi.RegionSize);
                }
            }
            finally
            {
                if (rentedBuffer != null) ArrayPool<byte>.Shared.Return(rentedBuffer);
                CloseHandle(handle);
            }
            return (result, IntPtr.Zero, 0);
        }

        /// <summary>
        /// Targeted castle scan — read only cached region. ~1-2ms.
        /// </summary>
        public static CastleScanResult ScanCastleDefendersFast(int pid, IntPtr address, int size)
        {
            var result = new CastleScanResult();
            if (address == IntPtr.Zero || size <= 0) return result;

            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return result;

            byte[]? rentedBuffer = null;
            try
            {
                int readSize = Math.Min(size, 1024 * 1024);
                rentedBuffer = ArrayPool<byte>.Shared.Rent(readSize);
                if (ReadProcessMemory(handle, address, rentedBuffer, readSize, out int bytesRead) && bytesRead > 0)
                {
                    string data = Encoding.ASCII.GetString(rentedBuffer, 0, bytesRead);
                    int defIdx = data.IndexOf("\"defenders\":[");
                    if (defIdx >= 0)
                        ParseCastleBlock(data, defIdx, result);
                }
            }
            finally
            {
                if (rentedBuffer != null) ArrayPool<byte>.Shared.Return(rentedBuffer);
                CloseHandle(handle);
            }
            return result;
        }

        private static void ParseCastleBlock(string data, int defIdx, CastleScanResult result)
        {
            int arrStart = defIdx + 13;
            int arrEnd = data.IndexOf(']', arrStart);
            if (arrEnd < 0) arrEnd = Math.Min(data.Length, arrStart + 2000);
            string defBlock = data.Substring(arrStart, arrEnd - arrStart);

            var defMatches = Regex.Matches(defBlock, "\"name\":\"([^\"]+)\"[^}]*\"hp\":(\\d+)");
            foreach (Match m in defMatches)
            {
                result.Defenders.Add(new DefenderInfo
                {
                    Name = m.Groups[1].Value,
                    Hp = int.Parse(m.Groups[2].Value)
                });
            }

            int ctxStart = Math.Max(0, defIdx - 500);
            string ctx = data.Substring(ctxStart, defIdx - ctxStart);

            var ownerMatch = Regex.Match(ctx, "\"owner_name\":\"([^\"]+)\"");
            if (ownerMatch.Success) result.OwnerName = ownerMatch.Groups[1].Value;

            var hpMatch = Regex.Match(ctx, "\"defender_hp\":([\\d.]+)");
            if (hpMatch.Success) result.DefenderHp = double.Parse(hpMatch.Groups[1].Value);

            var wallMatch = Regex.Match(ctx, "\"wall_hp\":([\\d.]+)");
            if (wallMatch.Success) result.WallHp = double.Parse(wallMatch.Groups[1].Value);

            var castleMatch = Regex.Match(ctx, "\"name\":\"([^\"]+ Castle)\"");
            if (castleMatch.Success) result.CastleName = castleMatch.Groups[1].Value;
        }

        // Backward-compatible wrappers
        public static CrewCharResult ScanCrewCharData(int pid)
        {
            var (result, _, _) = ScanCrewCharDataWithAddress(pid);
            return result;
        }

        public static CastleScanResult ScanCastleDefenders(int pid)
        {
            var (result, _, _) = ScanCastleDefendersWithAddress(pid);
            return result;
        }
    }
}
