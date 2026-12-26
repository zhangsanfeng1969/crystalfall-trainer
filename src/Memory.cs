using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Management;
using System.Runtime.InteropServices;

namespace CrystalfallTrainer
{
    static class Native
    {
        public const uint PROCESS_VM_READ = 0x0010;
        public const uint PROCESS_VM_WRITE = 0x0020;
        public const uint PROCESS_VM_OPERATION = 0x0008;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
        public const uint PROCESS_CREATE_THREAD = 0x0002;
        public const uint MEM_COMMIT = 0x1000;
        public const uint MEM_RESERVE = 0x2000;
        public const uint MEM_RELEASE = 0x8000;
        public const uint PAGE_EXECUTE_READWRITE = 0x40;

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr written);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualAllocEx(IntPtr h, IntPtr addr, IntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool VirtualFreeEx(IntPtr h, IntPtr addr, IntPtr size, uint type);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateRemoteThread(IntPtr h, IntPtr attrs, IntPtr stack, IntPtr start, IntPtr param, uint flags, out uint tid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualQueryEx(IntPtr h, IntPtr addr, out MEMORY_BASIC_INFORMATION mbi, IntPtr len);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool VirtualProtectEx(IntPtr h, IntPtr addr, IntPtr size, uint newProtect, out uint oldProtect);

        public static bool ReadBytes(IntPtr h, long addr, byte[] buf, int size)
        {
            IntPtr read;
            return ReadProcessMemory(h, new IntPtr(addr), buf, size, out read) && read.ToInt64() == size;
        }
        public static bool WriteBytes(IntPtr h, long addr, byte[] buf)
        {
            IntPtr written;
            return WriteProcessMemory(h, new IntPtr(addr), buf, buf.Length, out written) && written.ToInt64() == buf.Length;
        }
        public static ulong ReadU64(IntPtr h, long addr)
        {
            byte[] b = new byte[8];
            if (!ReadBytes(h, addr, b, 8)) return 0;
            return BitConverter.ToUInt64(b, 0);
        }
        public static uint ReadU32(IntPtr h, long addr)
        {
            byte[] b = new byte[4];
            if (!ReadBytes(h, addr, b, 4)) return 0;
            return BitConverter.ToUInt32(b, 0);
        }
        public static int ReadI32(IntPtr h, long addr)
        {
            byte[] b = new byte[4];
            if (!ReadBytes(h, addr, b, 4)) return 0;
            return BitConverter.ToInt32(b, 0);
        }
        public static ushort ReadU16(IntPtr h, long addr)
        {
            byte[] b = new byte[2];
            if (!ReadBytes(h, addr, b, 2)) return 0;
            return BitConverter.ToUInt16(b, 0);
        }
        public static short ReadI16(IntPtr h, long addr)
        {
            byte[] b = new byte[2];
            if (!ReadBytes(h, addr, b, 2)) return 0;
            return BitConverter.ToInt16(b, 0);
        }
        public static byte ReadU8(IntPtr h, long addr)
        {
            byte[] b = new byte[1];
            if (!ReadBytes(h, addr, b, 1)) return 0;
            return b[0];
        }
        public static bool WriteU64(IntPtr h, long addr, long v)
        {
            return WriteBytes(h, addr, BitConverter.GetBytes(v));
        }
        public static bool WriteI32(IntPtr h, long addr, int v)
        {
            return WriteBytes(h, addr, BitConverter.GetBytes(v));
        }
        public static bool WriteU32(IntPtr h, long addr, uint v)
        {
            return WriteBytes(h, addr, BitConverter.GetBytes(v));
        }
        public static bool WriteI16(IntPtr h, long addr, short v)
        {
            return WriteBytes(h, addr, BitConverter.GetBytes(v));
        }
        public static bool WriteU16(IntPtr h, long addr, ushort v)
        {
            return WriteBytes(h, addr, BitConverter.GetBytes(v));
        }
        public static bool WriteU8(IntPtr h, long addr, byte v)
        {
            return WriteBytes(h, addr, new byte[] { v });
        }
    }

    class ProcInfo
    {
        public int Pid;
        public string CommandLine;
        public ulong WorkingSet;
    }

    class StatsValues
    {
        public int Level;
        public int Experience;
        public int TalentPoints;
        public int Crystals;
        public int Life;
        public int MaxLife;
        public int Aether;
        public int MaxAether;
        public int Red;
        public int Yellow;
        public int Blue;
        public int CurrentLevelXp;
        public int CurrentLevelGap;
    }

    // ─────────────────────────────────────────────────────────────────────
    // 服务器端连接：只保留"货币 / 等级 / 属性 / 生命与以太"所需的读写能力。
    // ─────────────────────────────────────────────────────────────────────
    class ServerConnection : IDisposable
    {
        public int Pid;
        public string CommandLine;
        public IntPtr Handle;
        public long ModuleBase;
        public long ClassPtr;
        public long StatsAddr;
        public long NetworkObjectAddr;
        public long XpClassPtr;
        public int[] XpTable;
        public string SteamUser;
        public DateTime nextRescanTime = DateTime.MinValue;

        long remoteBlock;

        const int OFF_CODE = 0x000;
        const int OFF_ASM = 0x200;
        const int OFF_NS = 0x240;
        const int OFF_CLS = 0x280;
        const int OFF_RESULT = 0x300;
        const int OFF_ASM2 = 0x340;
        const int OFF_NS2 = 0x380;
        const int OFF_CLS2 = 0x3C0;
        const int OFF_RESULT2 = 0x3F0;
        const int OFF_DIRTY_CODE = 0x400;

        const long RVA_DOMAIN_GET = 0xB17020L;
        const long RVA_DOMAIN_ASSEMBLY_OPEN = 0xB17030L;
        const long RVA_ASSEMBLY_GET_IMAGE = 0x2830L;
        const long RVA_CLASS_FROM_NAME = 0xB16790L;
        const long RVA_THREAD_ATTACH = 0xB181B0L;
        const long RVA_DIRTY_SYNC_TYPE = 0x1AE9B80L;

        public const long RVA_ATTR_RED = 0xFB66F0L;
        public const long RVA_ATTR_YELLOW = 0xFB69B0L;
        public const long RVA_ATTR_BLUE = 0xFB6C70L;
        public const long RVA_REFRESH_LIFE_AETHER = 0x1150A30L;

        public static readonly long[] LockMethodRvas = new long[]
        {
            0x117A500L, 0x117A5D0L, 0x117A760L, 0x117A7B0L,
            0x117ACD0L, 0x117AD70L, 0x117AF00L, 0x117AFD0L
        };
        public static readonly int[] LockMethodLens = new int[] { 5, 5, 6, 5, 5, 5, 6, 5 };

        Dictionary<long, byte[]> lockOrig = new Dictionary<long, byte[]>();
        Dictionary<long, byte[]> lockHookOrig = new Dictionary<long, byte[]>();
        Dictionary<long, byte[]> attrOrig = new Dictionary<long, byte[]>();
        public bool LockPatched { get { return lockOrig.Count > 0 || lockHookOrig.Count > 0; } }
        public int AttrRed, AttrYellow, AttrBlue;

        long lockCave;
        long[] lockStubImmOffsets;

        public static readonly int[] DefaultXpTable = new int[]
        {
            0, 0, 30, 180, 450, 750, 1250, 2000, 2900, 3900,
            5000, 6300, 7900, 9700, 11700, 14300, 17300, 20800, 24900, 29600,
            35100, 41100, 48400, 56900, 66600, 77400, 89500, 104100, 121000, 139200,
            159700, 183900, 211800, 242000, 272300, 306300, 344600, 387600, 436100, 490600,
            551900, 620900, 698500, 784835, 895896, 1021647, 1144245, 1281554, 1461086, 1651028,
            1865661, 2145676, 2446070, 2788520, 3234928, 3720167, 4278192, 5005857, 5806794, 6735881,
            7948920, 9300236, 10881277, 12731094, 14895380, 17427594, 20740326, 24473585, 28878831, 34077020,
            40210884, 47448843, 55989634, 63847163, 72791269, 82260464
        };

        public static List<ProcInfo> FindServerProcesses()
        {
            List<ProcInfo> list = new List<ProcInfo>();
            try
            {
                ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine, WorkingSetSize FROM Win32_Process WHERE Name = 'Crystalfall.exe'");
                foreach (ManagementObject mo in searcher.Get())
                {
                    string cmd = Convert.ToString(mo["CommandLine"]);
                    if (cmd == null) continue;
                    if (cmd.IndexOf("-mode server", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (cmd.IndexOf("-localAllocator", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    ProcInfo pi = new ProcInfo();
                    pi.Pid = Convert.ToInt32(mo["ProcessId"]);
                    pi.CommandLine = cmd;
                    try { pi.WorkingSet = Convert.ToUInt64(mo["WorkingSetSize"]); } catch { pi.WorkingSet = 0; }
                    list.Add(pi);
                }
            }
            catch { }
            if (list.Count == 0)
            {
                try
                {
                    foreach (Process p in Process.GetProcessesByName("Crystalfall"))
                    {
                        try
                        {
                            if (p.MainWindowHandle == IntPtr.Zero)
                            {
                                ProcInfo pi = new ProcInfo();
                                pi.Pid = p.Id;
                                pi.CommandLine = "";
                                pi.WorkingSet = (ulong)p.WorkingSet64;
                                list.Add(pi);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            list.Sort(delegate(ProcInfo a, ProcInfo b) { return b.WorkingSet.CompareTo(a.WorkingSet); });
            return list;
        }

        public void Connect(int pid, string cmdLine)
        {
            Pid = pid;
            CommandLine = cmdLine ?? "";
            ParseSteamUser();
            Handle = Native.OpenProcess(
                Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE | Native.PROCESS_VM_OPERATION |
                Native.PROCESS_QUERY_INFORMATION | Native.PROCESS_CREATE_THREAD, false, pid);
            if (Handle == IntPtr.Zero)
                throw new Exception("OpenProcess 失败，错误码 " + Marshal.GetLastWin32Error() + "（请以管理员身份运行）");
            try
            {
                ModuleBase = GetModuleBase(pid, "GameAssembly.dll");
                if (ModuleBase == 0) throw new Exception("未找到 GameAssembly.dll 模块");
                remoteBlock = Native.VirtualAllocEx(Handle, IntPtr.Zero, (IntPtr)0x1000,
                    Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_EXECUTE_READWRITE).ToInt64();
                if (remoteBlock == 0) throw new Exception("VirtualAllocEx 失败，错误码 " + Marshal.GetLastWin32Error());
                ClassPtr = LookupClass("Assembly-CSharp", "Characters", "PlayerStatsView", OFF_ASM, OFF_NS, OFF_CLS, OFF_RESULT);
                if (ClassPtr == 0) throw new Exception("未找到 PlayerStatsView 类（il2cpp_class_from_name 返回 0）");
                XpClassPtr = LookupClass("Assembly-CSharp", "", "XPDatabaseSO", OFF_ASM2, OFF_NS2, OFF_CLS2, OFF_RESULT2);
                if (XpClassPtr != 0) XpTable = FindXpTable(XpClassPtr);
                if (XpTable == null) XpTable = DefaultXpTable;
                if (!Rescan()) throw new Exception("未找到活跃的 PlayerStatsView 对象（请确认已进入游戏世界）");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void ParseSteamUser()
        {
            SteamUser = "";
            if (string.IsNullOrEmpty(CommandLine)) return;
            int idx = CommandLine.IndexOf("-steamUser", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return;
            string rest = CommandLine.Substring(idx + 10).TrimStart();
            int end = 0;
            while (end < rest.Length && char.IsDigit(rest[end])) end++;
            if (end > 0) SteamUser = rest.Substring(0, end);
        }

        public static long GetModuleBase(int pid, string moduleName)
        {
            try
            {
                Process p = Process.GetProcessById(pid);
                foreach (ProcessModule m in p.Modules)
                {
                    if (string.Equals(m.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
                        return m.BaseAddress.ToInt64();
                }
            }
            catch { }
            return 0;
        }

        static void EmitMovImm64(List<byte> b, byte rex, byte opcode, long value)
        {
            b.Add(rex);
            b.Add(opcode);
            b.AddRange(BitConverter.GetBytes(value));
        }

        public static byte[] BuildLookupCode(long baseAddr, long asmAddr, long nsAddr, long clsAddr, long resultAddr)
        {
            List<byte> b = new List<byte>();
            b.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x38 });
            EmitMovImm64(b, 0x48, 0xB8, baseAddr + RVA_DOMAIN_GET);
            b.AddRange(new byte[] { 0xFF, 0xD0 });
            b.AddRange(new byte[] { 0x49, 0x89, 0xC4 });
            b.AddRange(new byte[] { 0x48, 0x89, 0xC1 });
            EmitMovImm64(b, 0x48, 0xB8, baseAddr + RVA_THREAD_ATTACH);
            b.AddRange(new byte[] { 0xFF, 0xD0 });
            b.AddRange(new byte[] { 0x4C, 0x89, 0xE1 });
            EmitMovImm64(b, 0x48, 0xBA, asmAddr);
            EmitMovImm64(b, 0x48, 0xB8, baseAddr + RVA_DOMAIN_ASSEMBLY_OPEN);
            b.AddRange(new byte[] { 0xFF, 0xD0 });
            b.AddRange(new byte[] { 0x48, 0x89, 0xC1 });
            EmitMovImm64(b, 0x48, 0xB8, baseAddr + RVA_ASSEMBLY_GET_IMAGE);
            b.AddRange(new byte[] { 0xFF, 0xD0 });
            b.AddRange(new byte[] { 0x48, 0x89, 0xC1 });
            EmitMovImm64(b, 0x48, 0xBA, nsAddr);
            EmitMovImm64(b, 0x49, 0xB8, clsAddr);
            EmitMovImm64(b, 0x48, 0xB8, baseAddr + RVA_CLASS_FROM_NAME);
            b.AddRange(new byte[] { 0xFF, 0xD0 });
            EmitMovImm64(b, 0x48, 0xB9, resultAddr);
            b.AddRange(new byte[] { 0x48, 0x89, 0x01 });
            b.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x38 });
            b.Add(0xC3);
            return b.ToArray();
        }

        static byte[] BuildDirtyCode(long baseAddr, long nbAddr)
        {
            List<byte> b = new List<byte>();
            b.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x28 });
            EmitMovImm64(b, 0x48, 0xB9, nbAddr);
            EmitMovImm64(b, 0x48, 0xB8, baseAddr + RVA_DIRTY_SYNC_TYPE);
            b.AddRange(new byte[] { 0xFF, 0xD0 });
            b.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x28 });
            b.Add(0xC3);
            return b.ToArray();
        }

        bool RunRemote(long codeAddr, int timeoutMs)
        {
            uint tid;
            IntPtr hThread = Native.CreateRemoteThread(Handle, IntPtr.Zero, IntPtr.Zero,
                new IntPtr(codeAddr), IntPtr.Zero, 0, out tid);
            if (hThread == IntPtr.Zero) return false;
            uint wait = Native.WaitForSingleObject(hThread, (uint)timeoutMs);
            Native.CloseHandle(hThread);
            return wait == 0;
        }

        long LookupClass(string asmName, string ns, string clsName, int offAsm, int offNs, int offCls, int offResult)
        {
            Native.WriteBytes(Handle, remoteBlock + offAsm, Encoding.UTF8.GetBytes(asmName + "\0"));
            Native.WriteBytes(Handle, remoteBlock + offNs, Encoding.UTF8.GetBytes(ns + "\0"));
            Native.WriteBytes(Handle, remoteBlock + offCls, Encoding.UTF8.GetBytes(clsName + "\0"));
            Native.WriteBytes(Handle, remoteBlock + offResult, new byte[8]);
            byte[] code = BuildLookupCode(ModuleBase, remoteBlock + offAsm, remoteBlock + offNs,
                remoteBlock + offCls, remoteBlock + offResult);
            Native.WriteBytes(Handle, remoteBlock + OFF_CODE, code);
            if (!RunRemote(remoteBlock + OFF_CODE, 5000)) return 0;
            return (long)Native.ReadU64(Handle, remoteBlock + offResult);
        }

        bool CallDirtySyncType(long nbAddr)
        {
            byte[] code = BuildDirtyCode(ModuleBase, nbAddr);
            if (!Native.WriteBytes(Handle, remoteBlock + OFF_DIRTY_CODE, code)) return false;
            return RunRemote(remoteBlock + OFF_DIRTY_CODE, 3000);
        }

        bool PatchRva(long rva, byte[] patch, Dictionary<long, byte[]> store)
        {
            if (store.ContainsKey(rva)) return true;
            long addr = ModuleBase + rva;
            byte[] orig = new byte[patch.Length];
            if (!Native.ReadBytes(Handle, addr, orig, orig.Length)) return false;
            uint oldProt;
            if (!Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(patch.Length), 0x40, out oldProt)) return false;
            bool ok = Native.WriteBytes(Handle, addr, patch);
            uint tmp;
            Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(patch.Length), oldProt, out tmp);
            if (ok) store[rva] = orig;
            return ok;
        }

        bool RestoreRva(long rva, Dictionary<long, byte[]> store)
        {
            byte[] orig;
            if (!store.TryGetValue(rva, out orig)) return true;
            long addr = ModuleBase + rva;
            uint oldProt;
            if (!Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(orig.Length), 0x40, out oldProt)) return false;
            bool ok = Native.WriteBytes(Handle, addr, orig);
            uint tmp;
            Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(orig.Length), oldProt, out tmp);
            if (ok) store.Remove(rva);
            return ok;
        }

        public bool ApplyLockPatches()
        {
            if (StatsAddr == 0) return false;
            bool all = true;
            if (lockCave == 0)
            {
                lockCave = AllocNear(ModuleBase + LockMethodRvas[0], 0x1000);
                if (lockCave == 0) return false;
            }
            if (lockStubImmOffsets == null)
            {
                List<byte> code = new List<byte>();
                lockStubImmOffsets = new long[LockMethodRvas.Length];
                for (int i = 0; i < LockMethodRvas.Length; i++)
                {
                    long rva = LockMethodRvas[i];
                    int len = LockMethodLens[i];
                    long stub = lockCave + i * 0x30;
                    code.Add(0x48); code.Add(0xB8);
                    lockStubImmOffsets[i] = code.Count;
                    code.AddRange(BitConverter.GetBytes((long)StatsAddr));
                    code.Add(0x48); code.Add(0x39); code.Add(0xC8);
                    code.Add(0x75); code.Add(0x01);
                    code.Add(0xC3);
                    byte[] orig = new byte[len];
                    if (!Native.ReadBytes(Handle, ModuleBase + rva, orig, len)) return false;
                    code.AddRange(orig);
                    long back = ModuleBase + rva + len;
                    long jmpAddr = lockCave + code.Count;
                    code.Add(0xE9);
                    code.AddRange(BitConverter.GetBytes((int)(back - (jmpAddr + 5))));
                    while (code.Count % 0x30 != 0) code.Add(0x90);
                }
                if (!Native.WriteBytes(Handle, lockCave, code.ToArray())) return false;
            }
            else
            {
                for (int i = 0; i < lockStubImmOffsets.Length; i++)
                {
                    if (!Native.WriteBytes(Handle, lockCave + lockStubImmOffsets[i], BitConverter.GetBytes((long)StatsAddr))) all = false;
                }
            }
            for (int i = 0; i < LockMethodRvas.Length; i++)
            {
                long rva = LockMethodRvas[i];
                int len = LockMethodLens[i];
                if (lockHookOrig.ContainsKey(rva)) continue;
                long addr = ModuleBase + rva;
                byte[] orig = new byte[len];
                if (!Native.ReadBytes(Handle, addr, orig, len)) { all = false; continue; }
                long stub = lockCave + i * 0x30;
                byte[] patch = new byte[len];
                patch[0] = 0xE9;
                Array.Copy(BitConverter.GetBytes((int)(stub - (addr + 5))), 0, patch, 1, 4);
                for (int k = 5; k < len; k++) patch[k] = 0x90;
                uint oldProt;
                if (!Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(len), 0x40, out oldProt)) { all = false; continue; }
                bool ok = Native.WriteBytes(Handle, addr, patch);
                uint tmp;
                Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(len), oldProt, out tmp);
                if (ok) lockHookOrig[rva] = orig; else all = false;
            }
            if (!PatchRva(RVA_REFRESH_LIFE_AETHER, new byte[] { 0xC3 }, lockOrig)) all = false;
            return all;
        }

        public void RestoreLockPatches()
        {
            foreach (long rva in new List<long>(lockHookOrig.Keys)) RestoreRva(rva, lockHookOrig);
            foreach (long rva in new List<long>(lockOrig.Keys)) RestoreRva(rva, lockOrig);
        }

        public bool ApplyAttributePatch(int red, int yellow, int blue)
        {
            if (red < 0) red = 0;
            if (red > 65535) red = 65535;
            if (yellow < 0) yellow = 0;
            if (yellow > 65535) yellow = 65535;
            if (blue < 0) blue = 0;
            if (blue > 65535) blue = 65535;
            long[] rvas = new long[] { RVA_ATTR_RED, RVA_ATTR_YELLOW, RVA_ATTR_BLUE };
            int[] vals = new int[] { red, yellow, blue };
            bool all = true;
            for (int i = 0; i < 3; i++)
            {
                long rva = rvas[i];
                long addr = ModuleBase + rva;
                if (!attrOrig.ContainsKey(rva))
                {
                    byte[] orig = new byte[11];
                    if (!Native.ReadBytes(Handle, addr, orig, 11)) { all = false; continue; }
                    byte[] patch = new byte[11];
                    patch[0] = 0xB8;
                    Array.Copy(BitConverter.GetBytes(vals[i]), 0, patch, 1, 4);
                    patch[5] = 0xC3;
                    for (int k = 6; k < 11; k++) patch[k] = 0x90;
                    uint oldProt;
                    if (!Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(11), 0x40, out oldProt)) { all = false; continue; }
                    bool ok = Native.WriteBytes(Handle, addr, patch);
                    uint tmp;
                    Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(11), oldProt, out tmp);
                    if (ok) attrOrig[rva] = orig; else all = false;
                }
                else
                {
                    if (!Native.WriteBytes(Handle, addr + 1, BitConverter.GetBytes(vals[i]))) all = false;
                }
            }
            AttrRed = red; AttrYellow = yellow; AttrBlue = blue;
            return all;
        }

        public void RestoreAttributePatch()
        {
            foreach (long rva in new List<long>(attrOrig.Keys)) RestoreRva(rva, attrOrig);
        }

        long AllocNear(long target, int size)
        {
            long lo = Math.Max(0x10000L, target - 0x70000000L);
            long hi = target + 0x70000000L;
            long addr = lo;
            Native.MEMORY_BASIC_INFORMATION mbi;
            IntPtr mbiSize = (IntPtr)Marshal.SizeOf(typeof(Native.MEMORY_BASIC_INFORMATION));
            while (addr < hi)
            {
                if (Native.VirtualQueryEx(Handle, new IntPtr(addr), out mbi, mbiSize) == IntPtr.Zero) break;
                long baseAddr = mbi.BaseAddress.ToInt64();
                long sz = mbi.RegionSize.ToInt64();
                if (sz <= 0) break;
                if (mbi.State == 0x10000 && sz >= size)
                {
                    long cand = (baseAddr + 0xFFFF) & ~0xFFFFL;
                    if (cand + size <= baseAddr + sz && Math.Abs(cand - target) < 0x70000000L)
                    {
                        IntPtr p = Native.VirtualAllocEx(Handle, new IntPtr(cand), new IntPtr(size),
                            Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_EXECUTE_READWRITE);
                        if (p != IntPtr.Zero) return p.ToInt64();
                    }
                }
                long next = baseAddr + sz;
                if (next <= addr) break;
                addr = next;
            }
            return 0;
        }

        public void ScanMemory(long pat1, long pat2, List<long> hits1, List<long> hits2)
        {
            long addr = 0x10000;
            long maxAddr = 0x7FFFFFFFFFFF;
            Native.MEMORY_BASIC_INFORMATION mbi;
            IntPtr mbiSize = (IntPtr)Marshal.SizeOf(typeof(Native.MEMORY_BASIC_INFORMATION));
            byte[] buf = new byte[4 * 1024 * 1024];
            while (addr < maxAddr)
            {
                if (Native.VirtualQueryEx(Handle, new IntPtr(addr), out mbi, mbiSize) == IntPtr.Zero) break;
                long baseAddr = mbi.BaseAddress.ToInt64();
                long regionSize = mbi.RegionSize.ToInt64();
                if (regionSize <= 0) break;
                bool readable = (mbi.State == 0x1000) && ((mbi.Protect & 0x01) == 0) && ((mbi.Protect & 0x100) == 0);
                if (readable && regionSize <= 1024L * 1024 * 1024)
                {
                    long pos = baseAddr;
                    long end = baseAddr + regionSize;
                    while (pos < end)
                    {
                        int chunk = (int)Math.Min((long)buf.Length, end - pos);
                        IntPtr read;
                        if (Native.ReadProcessMemory(Handle, new IntPtr(pos), buf, chunk, out read) && read.ToInt64() > 0)
                        {
                            ScanChunk(buf, (int)read.ToInt64(), pos, pat1, pat2, hits1, hits2);
                        }
                        pos += chunk;
                    }
                }
                long next = baseAddr + regionSize;
                if (next <= addr) break;
                addr = next;
            }
        }

        unsafe void ScanChunk(byte[] buf, int n, long baseAddr, long pat1, long pat2, List<long> hits1, List<long> hits2)
        {
            fixed (byte* p = buf)
            {
                ulong* q = (ulong*)p;
                int count = n / 8;
                ulong p1 = (ulong)pat1;
                ulong p2 = (ulong)pat2;
                for (int i = 0; i < count; i++)
                {
                    ulong v = q[i];
                    if (v == p1) hits1.Add(baseAddr + (long)i * 8);
                    if (p2 != 0 && v == p2 && hits2 != null) hits2.Add(baseAddr + (long)i * 8);
                }
            }
        }

        int[] FindXpTable(long classPtr)
        {
            List<long> hits = new List<long>();
            ScanMemory(classPtr, 0, hits, null);
            foreach (long hit in hits)
            {
                long arr = (long)Native.ReadU64(Handle, hit + 0x18);
                if (arr < 0x10000000000L) continue;
                uint len = Native.ReadU32(Handle, arr + 0x18);
                if (len < 10 || len > 200) continue;
                byte[] raw = new byte[len * 4];
                if (!Native.ReadBytes(Handle, arr + 0x20, raw, raw.Length)) continue;
                int[] table = new int[len];
                bool ok = true;
                for (int i = 0; i < len; i++)
                {
                    table[i] = BitConverter.ToInt32(raw, i * 4);
                    if (table[i] < 0) { ok = false; break; }
                    if (i > 0 && table[i] < table[i - 1]) { ok = false; break; }
                }
                if (ok && table[0] == 0 && table[len - 1] > 0) return table;
            }
            return null;
        }

        public bool IsValidStats(long addr)
        {
            if (addr < 0x10000000000L) return false;
            long no = (long)Native.ReadU64(Handle, addr + 0x30);
            if (no < 0x10000000000L) return false;
            if (Native.ReadU8(Handle, no + 0x13A) != 1) return false;
            uint objectId = Native.ReadU32(Handle, no + 0x34);
            if (objectId == 0 || objectId == 0xFFFF) return false;
            long levelSv = (long)Native.ReadU64(Handle, addr + 0x148);
            if (levelSv < 0x10000000000L) return false;
            short level = Native.ReadI16(Handle, levelSv + 0x66);
            if (level < 1 || level > 100) return false;
            long lifeSv = (long)Native.ReadU64(Handle, addr + 0xE8);
            if (lifeSv < 0x10000000000L) return false;
            int life = Native.ReadI32(Handle, lifeSv + 0x74);
            if (life < 0) return false;
            long maxLifeSv = (long)Native.ReadU64(Handle, addr + 0xF0);
            if (maxLifeSv < 0x10000000000L) return false;
            long aetherSv = (long)Native.ReadU64(Handle, addr + 0xF8);
            if (aetherSv < 0x10000000000L) return false;
            long maxAetherSv = (long)Native.ReadU64(Handle, addr + 0x100);
            if (maxAetherSv < 0x10000000000L) return false;
            long redSv = (long)Native.ReadU64(Handle, addr + 0x108);
            if (redSv < 0x10000000000L) return false;
            long yellowSv = (long)Native.ReadU64(Handle, addr + 0x110);
            if (yellowSv < 0x10000000000L) return false;
            long blueSv = (long)Native.ReadU64(Handle, addr + 0x118);
            if (blueSv < 0x10000000000L) return false;
            long crystalsSv = (long)Native.ReadU64(Handle, addr + 0x260);
            if (crystalsSv < 0x10000000000L) return false;
            long expSv = (long)Native.ReadU64(Handle, addr + 0x268);
            if (expSv < 0x10000000000L) return false;
            long talentSv = (long)Native.ReadU64(Handle, addr + 0x270);
            if (talentSv < 0x10000000000L) return false;
            return true;
        }

        public bool Rescan()
        {
            List<long> hits = new List<long>();
            ScanMemory(ClassPtr, 0, hits, null);
            long best = 0;
            int bestLevel = -1;
            uint bestObjectId = 0;
            foreach (long hit in hits)
            {
                if (!IsValidStats(hit)) continue;
                long no = (long)Native.ReadU64(Handle, hit + 0x30);
                uint objectId = Native.ReadU32(Handle, no + 0x34);
                long levelSv = (long)Native.ReadU64(Handle, hit + 0x148);
                int level = Native.ReadI16(Handle, levelSv + 0x66);
                if (level > bestLevel || (level == bestLevel && objectId > bestObjectId))
                {
                    best = hit;
                    bestLevel = level;
                    bestObjectId = objectId;
                }
            }
            if (best == 0) return false;
            StatsAddr = best;
            NetworkObjectAddr = (long)Native.ReadU64(Handle, best + 0x30);
            return true;
        }

        public StatsValues ReadValues()
        {
            StatsValues v = new StatsValues();
            long sv;
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x148); v.Level = Native.ReadI16(Handle, sv + 0x66);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x268); v.Experience = Native.ReadI32(Handle, sv + 0x74);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x270); v.TalentPoints = Native.ReadI32(Handle, sv + 0x74);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x260); v.Crystals = Native.ReadI32(Handle, sv + 0x74);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0xE8); v.Life = Native.ReadI32(Handle, sv + 0x74);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0xF0); v.MaxLife = Native.ReadI32(Handle, sv + 0x74);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0xF8); v.Aether = Native.ReadI32(Handle, sv + 0x74);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x100); v.MaxAether = Native.ReadI32(Handle, sv + 0x74);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x108); v.Red = Native.ReadU16(Handle, sv + 0x66);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x110); v.Yellow = Native.ReadU16(Handle, sv + 0x66);
            sv = (long)Native.ReadU64(Handle, StatsAddr + 0x118); v.Blue = Native.ReadU16(Handle, sv + 0x66);
            v.CurrentLevelXp = Native.ReadI32(Handle, StatsAddr + 0x2D0);
            v.CurrentLevelGap = Native.ReadI32(Handle, StatsAddr + 0x2D4);
            return v;
        }

        void WriteSyncVarInt(long sv, int value)
        {
            Native.WriteI32(Handle, sv + 0x74, value);
            Native.WriteU8(Handle, sv + 0x20, 1);
        }
        void WriteSyncVarShort(long sv, short value)
        {
            Native.WriteI16(Handle, sv + 0x66, value);
            Native.WriteU8(Handle, sv + 0x20, 1);
        }
        void WriteSyncVarUShort(long sv, ushort value)
        {
            Native.WriteU16(Handle, sv + 0x66, value);
            Native.WriteU8(Handle, sv + 0x20, 1);
        }

        public static void GetLevelXp(int[] table, int level, out int exp, out int gap)
        {
            if (level < 1) level = 1;
            if (level > 200) level = 200;
            if (level < table.Length)
            {
                exp = table[level];
                gap = (level < table.Length - 1) ? (table[level + 1] - table[level]) : 0;
            }
            else
            {
                int last = table.Length - 1;
                int step = (last >= 1) ? (table[last] - table[last - 1]) : 0;
                exp = table[last] + (level - last) * step;
                gap = step;
            }
        }

        public bool Apply(int crystals, int level, int talent, int red, int yellow, int blue,
            int maxLife, int life, int maxAether, int aether, out string msg)
        {
            msg = "";
            if (StatsAddr == 0 || !IsValidStats(StatsAddr))
            {
                if (!Rescan()) { msg = "未找到活跃的角色数据（请确认已进入游戏世界）"; return false; }
            }
            int[] table = (XpTable != null && XpTable.Length >= 2) ? XpTable : DefaultXpTable;
            if (level < 1) level = 1;
            if (level > 200) level = 200;
            if (maxLife < 1) maxLife = 1;
            if (maxAether < 1) maxAether = 1;
            if (life < 0) life = 0;
            if (life > maxLife) life = maxLife;
            if (aether < 0) aether = 0;
            if (aether > maxAether) aether = maxAether;
            if (red < 0) red = 0;
            if (red > 65535) red = 65535;
            if (yellow < 0) yellow = 0;
            if (yellow > 65535) yellow = 65535;
            if (blue < 0) blue = 0;
            if (blue > 65535) blue = 65535;
            if (talent < 0) talent = 0;
            if (crystals < 0) crystals = 0;

            int exp, gap;
            GetLevelXp(table, level, out exp, out gap);

            long svLife = (long)Native.ReadU64(Handle, StatsAddr + 0xE8);
            long svMaxLife = (long)Native.ReadU64(Handle, StatsAddr + 0xF0);
            long svAether = (long)Native.ReadU64(Handle, StatsAddr + 0xF8);
            long svMaxAether = (long)Native.ReadU64(Handle, StatsAddr + 0x100);
            long svRed = (long)Native.ReadU64(Handle, StatsAddr + 0x108);
            long svYellow = (long)Native.ReadU64(Handle, StatsAddr + 0x110);
            long svBlue = (long)Native.ReadU64(Handle, StatsAddr + 0x118);
            long svLevel = (long)Native.ReadU64(Handle, StatsAddr + 0x148);
            long svCrystals = (long)Native.ReadU64(Handle, StatsAddr + 0x260);
            long svExp = (long)Native.ReadU64(Handle, StatsAddr + 0x268);
            long svTalent = (long)Native.ReadU64(Handle, StatsAddr + 0x270);

            WriteSyncVarInt(svCrystals, crystals);
            WriteSyncVarShort(svLevel, (short)level);
            WriteSyncVarInt(svExp, exp);
            WriteSyncVarInt(svTalent, talent);
            WriteSyncVarUShort(svRed, (ushort)red);
            WriteSyncVarUShort(svYellow, (ushort)yellow);
            WriteSyncVarUShort(svBlue, (ushort)blue);
            WriteSyncVarInt(svMaxLife, maxLife);
            WriteSyncVarInt(svLife, life);
            WriteSyncVarInt(svMaxAether, maxAether);
            WriteSyncVarInt(svAether, aether);
            Native.WriteI32(Handle, StatsAddr + 0x2D0, 0);
            Native.WriteI32(Handle, StatsAddr + 0x2D4, gap);
            Native.WriteU8(Handle, StatsAddr + 0xE0, 0);
            if (!CallDirtySyncType(StatsAddr)) { msg = "DirtySyncType 调用失败"; return false; }
            Thread.Sleep(150);
            StatsValues v = ReadValues();
            bool allMatch = ValuesMatch(v, crystals, level, exp, talent, red, yellow, blue, maxLife, life, maxAether, aether);
            if (!allMatch)
            {
                WriteSyncVarInt(svCrystals, crystals);
                WriteSyncVarShort(svLevel, (short)level);
                WriteSyncVarInt(svExp, exp);
                WriteSyncVarInt(svTalent, talent);
                WriteSyncVarUShort(svRed, (ushort)red);
                WriteSyncVarUShort(svYellow, (ushort)yellow);
                WriteSyncVarUShort(svBlue, (ushort)blue);
                WriteSyncVarInt(svMaxLife, maxLife);
                WriteSyncVarInt(svLife, life);
                WriteSyncVarInt(svMaxAether, maxAether);
                WriteSyncVarInt(svAether, aether);
                Native.WriteI32(Handle, StatsAddr + 0x2D0, 0);
                Native.WriteI32(Handle, StatsAddr + 0x2D4, gap);
                Native.WriteU8(Handle, StatsAddr + 0xE0, 0);
                if (!CallDirtySyncType(StatsAddr)) { msg = "DirtySyncType 重试失败"; return false; }
                Thread.Sleep(150);
                v = ReadValues();
                allMatch = ValuesMatch(v, crystals, level, exp, talent, red, yellow, blue, maxLife, life, maxAether, aether);
            }
            if (!allMatch)
            {
                msg = string.Format("服务器数值校验不一致（等级 {0}，Shards {1}，生命 {2}/{3}，以太 {4}/{5}，属性 {6}/{7}/{8}）",
                    v.Level, v.Crystals, v.Life, v.MaxLife, v.Aether, v.MaxAether, v.Red, v.Yellow, v.Blue);
                return false;
            }
            return true;
        }

        static bool ValuesMatch(StatsValues v, int crystals, int level, int exp, int talent,
            int red, int yellow, int blue, int maxLife, int life, int maxAether, int aether)
        {
            return v.Crystals == crystals && v.Level == level && v.Experience == exp && v.TalentPoints == talent
                && v.Red == red && v.Yellow == yellow && v.Blue == blue
                && v.MaxLife == maxLife && v.Life == life && v.MaxAether == maxAether && v.Aether == aether;
        }

        public bool ApplyLock(int red, int yellow, int blue, int maxLife, int life, int maxAether, int aether, out string msg)
        {
            msg = "";
            if (StatsAddr == 0 || !IsValidStats(StatsAddr))
            {
                if (DateTime.Now < nextRescanTime) { msg = "等待角色数据..."; return false; }
                if (!Rescan())
                {
                    nextRescanTime = DateTime.Now.AddSeconds(3);
                    msg = "等待角色数据...";
                    return false;
                }
            }
            if (maxLife < 1) maxLife = 1;
            if (maxAether < 1) maxAether = 1;
            if (life < 0) life = 0;
            if (life > maxLife) life = maxLife;
            if (aether < 0) aether = 0;
            if (aether > maxAether) aether = maxAether;
            if (red < 0) red = 0;
            if (red > 65535) red = 65535;
            if (yellow < 0) yellow = 0;
            if (yellow > 65535) yellow = 65535;
            if (blue < 0) blue = 0;
            if (blue > 65535) blue = 65535;

            long svLife = (long)Native.ReadU64(Handle, StatsAddr + 0xE8);
            long svMaxLife = (long)Native.ReadU64(Handle, StatsAddr + 0xF0);
            long svAether = (long)Native.ReadU64(Handle, StatsAddr + 0xF8);
            long svMaxAether = (long)Native.ReadU64(Handle, StatsAddr + 0x100);
            long svRed = (long)Native.ReadU64(Handle, StatsAddr + 0x108);
            long svYellow = (long)Native.ReadU64(Handle, StatsAddr + 0x110);
            long svBlue = (long)Native.ReadU64(Handle, StatsAddr + 0x118);
            if (svLife < 0x10000000000L || svMaxLife < 0x10000000000L ||
                svAether < 0x10000000000L || svMaxAether < 0x10000000000L ||
                svRed < 0x10000000000L || svYellow < 0x10000000000L || svBlue < 0x10000000000L)
            {
                msg = "角色数据指针无效";
                return false;
            }
            WriteSyncVarInt(svMaxLife, maxLife);
            WriteSyncVarInt(svLife, life);
            WriteSyncVarInt(svMaxAether, maxAether);
            WriteSyncVarInt(svAether, aether);
            WriteSyncVarUShort(svRed, (ushort)red);
            WriteSyncVarUShort(svYellow, (ushort)yellow);
            WriteSyncVarUShort(svBlue, (ushort)blue);
            Native.WriteU8(Handle, StatsAddr + 0xE0, 0);
            if (!CallDirtySyncType(StatsAddr)) { msg = "DirtySyncType 调用失败"; return false; }
            return true;
        }

        public void Dispose()
        {
            try
            {
                if (Handle != IntPtr.Zero)
                {
                    try { RestoreLockPatches(); } catch { }
                    try { RestoreAttributePatch(); } catch { }
                    if (lockCave != 0)
                    {
                        try { Native.VirtualFreeEx(Handle, new IntPtr(lockCave), IntPtr.Zero, Native.MEM_RELEASE); } catch { }
                        lockCave = 0;
                    }
                    if (remoteBlock != 0)
                    {
                        Native.VirtualFreeEx(Handle, new IntPtr(remoteBlock), IntPtr.Zero, Native.MEM_RELEASE);
                        remoteBlock = 0;
                    }
                    Native.CloseHandle(Handle);
                    Handle = IntPtr.Zero;
                }
            }
            catch { }
        }
    }
}
