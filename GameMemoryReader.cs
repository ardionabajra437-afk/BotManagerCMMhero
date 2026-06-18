using System;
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
        public int FullScanCounter; // ticks since last full scan (for stale detection)
    }

    /// <summary>
    /// Bot state derived from launcher window title.
    /// </summary>
    public enum BotState
    {
        Unknown,
        Idle,       // "Idle" — game not running
        Opening,    // "Opening Ninja Sage" — loading
        Village,    // "Crew Village" — in lobby
        Battle,     // "Crew Battle" — in mission
        Paused      // "(Paused)" — paused
    }

    public class GameMemoryReader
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
        /// Full scan — walk all memory regions of a Ninja Sage process.
        /// Also returns the address of the first region containing materials for caching.
        /// </summary>
        public static (int vitality, int golden, IntPtr cachedAddr, int cachedSize) ScanMaterialsWithAddress(int pid)
        {
            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero)
                return (0, 0, IntPtr.Zero, 0);

            try
            {
                byte[] buffer = new byte[1024 * 1024];
                IntPtr address = (IntPtr)0x10000;
                int vitality = 0, golden = 0;
                IntPtr firstAddr = IntPtr.Zero;
                int firstSize = 0;

                while ((long)address < 0x7FFFFFFF)
                {
                    if (!VirtualQueryEx(handle, address, out MEMORY_BASIC_INFORMATION mbi, Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()))
                        break;

                    if (mbi.State == MEM_COMMIT && (mbi.Protect & PAGE_READABLE) != 0)
                    {
                        int regionSize = (int)(long)mbi.RegionSize;
                        int readSize = Math.Min(regionSize, buffer.Length);

                        if (ReadProcessMemory(handle, mbi.BaseAddress, buffer, readSize, out int bytesRead) && bytesRead > 0)
                        {
                            string data = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                            var matches = Regex.Matches(data, @"(?:material_\d+:\d+,){5,}");
                            foreach (Match match in matches)
                            {
                                var (v, g) = ParseMaterials(match.Value);
                                if (v > 0) vitality = v;
                                if (g > 0) golden = g;

                                if (firstAddr == IntPtr.Zero)
                                {
                                    firstAddr = mbi.BaseAddress;
                                    firstSize = regionSize;
                                }
                            }
                        }
                    }

                    address = (IntPtr)((long)mbi.BaseAddress + (long)mbi.RegionSize);
                }

                return (vitality, golden, firstAddr, firstSize);
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        /// <summary>
        /// Original full scan (backward compatible). Use ScanMaterialsWithAddress for caching.
        /// </summary>
        public static (int vitality, int golden) ScanMaterials(int pid)
        {
            var (v, g, _, _) = ScanMaterialsWithAddress(pid);
            return (v, g);
        }

        /// <summary>
        /// Targeted scan — read only one cached memory region. Returns (vit, gold, success).
        /// ~2ms instead of ~3000ms. Returns (-1, -1, false) on failure.
        /// </summary>
        public static (int vitality, int golden, bool success) ScanMaterialsFast(int pid, IntPtr address, int size)
        {
            if (address == IntPtr.Zero || size <= 0)
                return (-1, -1, false);

            IntPtr handle = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
            if (handle == IntPtr.Zero)
                return (-1, -1, false);

            try
            {
                byte[] buffer = new byte[Math.Min(size, 1024 * 1024)];
                if (ReadProcessMemory(handle, address, buffer, buffer.Length, out int bytesRead) && bytesRead > 0)
                {
                    string data = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                    var match = Regex.Match(data, @"(?:material_\d+:\d+,){5,}");
                    if (match.Success)
                    {
                        var (v, g) = ParseMaterials(match.Value);
                        return (v, g, true);
                    }
                }
                return (0, 0, false);
            }
            catch
            {
                return (-1, -1, false);
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        /// <summary>
        /// Read launcher window title to determine bot state.
        /// Returns the MainWindowTitle of the launcher process.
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
            if (t.Contains("crew")) return BotState.Battle; // "Crew" without sub-state → assume running
            return BotState.Unknown;
        }

        /// <summary>
        /// Get process tree: launcher (CMMheroPatcher / CMMhero NS Bot) -> Ninja Sage mapping.
        /// Now also returns launcher titles per directory.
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
    }
}
