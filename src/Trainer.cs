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
    // ─────────────────────────────────────────────────────────────────────
    // 客户端补丁：只保留"属性公式接管"，让修改后的力量/敏捷/智力不被面板重算覆盖。
    // ─────────────────────────────────────────────────────────────────────
    class ClientPatcher : IDisposable
    {
        public int Pid;
        public IntPtr Handle;
        public long ModuleBase;
        Dictionary<long, byte[]> saved = new Dictionary<long, byte[]>();

        public static int FindClientPid()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("Crystalfall"))
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero) return p.Id; } catch { }
                }
            }
            catch { }
            return 0;
        }

        public bool Open()
        {
            int pid = FindClientPid();
            if (pid == 0) return false;
            Pid = pid;
            Handle = Native.OpenProcess(
                Native.PROCESS_VM_READ | Native.PROCESS_VM_WRITE | Native.PROCESS_VM_OPERATION | Native.PROCESS_QUERY_INFORMATION,
                false, pid);
            if (Handle == IntPtr.Zero) return false;
            ModuleBase = ServerConnection.GetModuleBase(pid, "GameAssembly.dll");
            if (ModuleBase == 0) { Dispose(); return false; }
            return true;
        }

        public bool ApplyAttributePatch(int red, int yellow, int blue)
        {
            if (red < 0) red = 0;
            if (red > 65535) red = 65535;
            if (yellow < 0) yellow = 0;
            if (yellow > 65535) yellow = 65535;
            if (blue < 0) blue = 0;
            if (blue > 65535) blue = 65535;
            long[] rvas = new long[] { ServerConnection.RVA_ATTR_RED, ServerConnection.RVA_ATTR_YELLOW, ServerConnection.RVA_ATTR_BLUE };
            int[] vals = new int[] { red, yellow, blue };
            bool all = true;
            for (int i = 0; i < 3; i++)
            {
                long rva = rvas[i];
                long addr = ModuleBase + rva;
                if (!saved.ContainsKey(rva))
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
                    if (ok) saved[rva] = orig; else all = false;
                }
                else
                {
                    if (!Native.WriteBytes(Handle, addr + 1, BitConverter.GetBytes(vals[i]))) all = false;
                }
            }
            return all;
        }

        public void RestoreAttributePatch()
        {
            RestoreOne(ServerConnection.RVA_ATTR_RED);
            RestoreOne(ServerConnection.RVA_ATTR_YELLOW);
            RestoreOne(ServerConnection.RVA_ATTR_BLUE);
        }

        void RestoreOne(long rva)
        {
            try
            {
                byte[] orig;
                if (!saved.TryGetValue(rva, out orig)) return;
                long addr = ModuleBase + rva;
                uint oldProt;
                if (!Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(orig.Length), 0x40, out oldProt)) return;
                Native.WriteBytes(Handle, addr, orig);
                uint tmp;
                Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(orig.Length), oldProt, out tmp);
                saved.Remove(rva);
            }
            catch { }
        }

        public void RestoreAll()
        {
            foreach (long rva in new List<long>(saved.Keys))
            {
                try
                {
                    byte[] orig = saved[rva];
                    long addr = ModuleBase + rva;
                    uint oldProt;
                    if (!Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(orig.Length), 0x40, out oldProt)) continue;
                    Native.WriteBytes(Handle, addr, orig);
                    uint tmp;
                    Native.VirtualProtectEx(Handle, new IntPtr(addr), new IntPtr(orig.Length), oldProt, out tmp);
                    saved.Remove(rva);
                }
                catch { }
            }
        }

        public void Dispose()
        {
            try
            {
                if (Handle != IntPtr.Zero)
                {
                    try { RestoreAll(); } catch { }
                    Native.CloseHandle(Handle);
                    Handle = IntPtr.Zero;
                }
            }
            catch { }
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // 主界面：上半部分（货币与等级 / 属性 / 生命与以太 / 应用修改）可用，
    // 下半部分功能区只保留灰色占位，全部禁用，无任何处理逻辑。
    // ─────────────────────────────────────────────────────────────────────
    public class MainForm : Form
    {
        ServerConnection conn = null;
        ClientPatcher clientPatcher = null;
        System.Windows.Forms.Timer lockTimer;
        bool lockBusy = false;
        int lockCount = 0;
        long lastStatsAddr = 0;
        DateTime nextConnCheck = DateTime.MinValue;
        DateTime nextReconnectTime = DateTime.MinValue;

        Label lblStatus, lblXpInfo, lblLockStatus, lblHint, lblFooter, lblEdition;
        Button btnRefresh, btnBackup, btnApply, btnFull, btnLevelUp;
        NumericUpDown numCrystals, numLevel, numTalent, numRed, numYellow, numBlue, numMaxLife, numLife, numMaxAether, numAether;
        CheckBox chkLock, chkTopMost;

        // 加好友二维码：PNG 以 Base64 内联，程序不依赖任何外部文件。
        static readonly string UnlockQrBase64 =
            "iVBORw0KGgoAAAANSUhEUgAAALQAAAC0AQAAAAAVtjufAAAF2klEQVR4nNVXz28bRRT+dr2p60uxfSIFkVGcExdK6IFDxQ7qj0Sc" +
            "uHGnPcCtNyKkskNL1Fii0h4BCbVCvXHiFlWIbpqY+NAq+QMCuLGlBAm1a1NUT7K7g96O17t2bCfXPkXr7Hj83rz3vve9N4bCKGmb" +
            "I5eBV2f9qWFY2ZXQMAwBEw0gkuENm5Vkfd1mhQCABxMekMRC0KMLoDFWP5RwFA8VSaiUY0v/HdWY8U3kBO4dAujgEOo+gI/xJp0n" +
            "cxgB1SBbJv2R/SGJjuw3mJHsx5qJPIAzyMPY8U5BGhy93dIS6x77/IXpPf17/0RxMxN/i/pd68nja3Kenmhn96+oyjwDFC8P6Ylo" +
            "exrBsXYt/bGEP+jDWBvcL7eV4PcQfoZ5OaBnNXrYEMCOiq0c45cJcP29ZbDEpLqtVENlxHdURPmK4x/e4ADq65XyqPh7qfKBfPG+" +
            "84QHAAP6Acz4SV5uekbj+vssOJPPnN/oxc3biYDTvfVEaVYo5A0gHwSRY9/9a2uveSjJqOMbx9RvrVJuV8U675wgbiQm2GmNfy3j" +
            "9dfVbLm6sjnXAcJLKBfc0JljOj5KhyTBg6eG4omT6edwn4gWP+sCrXmE9VYrib9YhWq8JP0NBKIR52u0aLuCw2AFMsdgCWZOsosm" +
            "bxP4Oqy6uG4zSKFsNkE/4jzGcqK4haLD5PJiC9PVupoDk7WrcdzgEWICIh6BCD6EjttoGa9/U7x48CPU0vkfsK0EDp7EQDURec8+" +
            "+QfRz39+gVV4UL8SC+l4+qPjViz18KAhKcjPY/KFun5X5QLCa2m+kGU5L80LsqjgcR0lQsGcSYtJbe7aJbUV2bTztab9ejf41O7V" +
            "r8JqFJ+rqxrDcYvokVo3YVkoYNHUPpVYyRKXsn6FdKJckMFDaxdYjvmBRFYX1yvj8WD17fRFvEH4SDwJMCOQy/ilondLKrhyAY6P" +
            "XLPdXdn4yta84T+n4xtCai/EQaK3SI+hiurrzz3/bUD/71eVuvvYCfJbbyGn2jJQka18EwcecH2VyOVe/PtADJ27+F5GvYlTHBCL" +
            "9P+zRgbtfbt59bCb2qU6mm3LmFc9C61OESFXA3FTSz8lNJG1G1C2+q9pXqYCU01l8lJvzsMNF3sthwE1Ac0/vsYb6aAvvZR/BG2l" +
            "pkYSZ9QEpsoo4j59GRE/4G1OzzRfcIKsXyHfLRHjAV6A3U6hepkUZfGwPRA38KKhcdEuwkTRErR/At7ULLC8oPGmykU3dDjr5zo6" +
            "UkdHZbL+egtnZb1Xp+DTtNDj7ZfwglihRXXk0YySJgJIepT2ywLVkaWHB4O54MxgE/ihVuFM9vmBFdxaJa4jfbRgqNsm6LZS65xP" +
            "5h90SnJ5gXfasnbRZtOoiVYPD34vbnRUP4OHYu/XGsl8Mr/t4wVcqGvAHey3Ogch9jjp2cEzgo4HBGInojramTj/WCiC5lCyux/A" +
            "yIm9iXxe4yjJcGGuAzcU6MjqZTvps/4gHpDxy8wsHxO3JvG24mASaIG5dcWTvIgkbtSPPK1/rF9TgAuTQ1gCZbjn4m473u5Gk7dB" +
            "HjEp1iuM/JrAqyb5ZfRe4k5kiUl+WfGH/PZgzWt/d+HBmifz4c01mvO19PEwqo5E5v947lLD4sf3iAOJzbnO2eq24vMHYaj5Rw+L" +
            "EVXTEs35QdqP1Ci/dPRmOQqWwIfMsG5q/rk1NK8mdskzuUxELG84NisQIaVzaTAqbkj7EmEjHo7VbS83Uj+dXWKTg7k1Z45NV2si" +
            "7uOZuBESqM9OmLus1C/hf3Tuv8dfXrzyCw3X6rZnjLELyOXLc2hjZUOxQlUQER4zry6aREo03RVj1B2jH8vkC8JLLcANae4amkqj" +
            "kXiAfiW8Hb1HxJLcI6Aq89LFBjrTd0LnPOnXFiI06EIJ+IF49HzMva9/r1TD4uv7RfBYvbTvBlvq38Pvg609x+6td79xdmdmuguq" +
            "2T7dXXj0Ac1FPK2XDE2Y1CmTSwbRUBGC7pbH3SOG5VVZ/x9iTKAH+T8PkQAAAABJRU5ErkJggg==";

        static Image LoadUnlockQr()
        {
            byte[] bytes = Convert.FromBase64String(UnlockQrBase64);
            MemoryStream ms = new MemoryStream(bytes, false);
            return Image.FromStream(ms);
        }

        public MainForm()
        {
            Text = "Crystalfall 修改器 v1.4（锁定版）";
            ClientSize = new Size(537, 996);
            AutoScroll = true;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildUi();
            lockTimer = new System.Windows.Forms.Timer();
            lockTimer.Interval = 800;
            lockTimer.Tick += new EventHandler(LockTimer_Tick);
            Shown += new EventHandler(MainForm_Shown);
            FormClosing += new FormClosingEventHandler(MainForm_FormClosing);
        }

        void BuildUi()
        {
            lblStatus = new Label();
            lblStatus.Bounds = new Rectangle(12, 8, 496, 20);
            lblStatus.Text = "状态：正在查找游戏服务器进程...";
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblStatus);

            btnRefresh = new Button();
            btnRefresh.Bounds = new Rectangle(12, 32, 120, 26);
            btnRefresh.Text = "刷新/重新连接";
            btnRefresh.Click += new EventHandler(btnRefresh_Click);
            Controls.Add(btnRefresh);

            btnBackup = new Button();
            btnBackup.Bounds = new Rectangle(140, 32, 100, 26);
            btnBackup.Text = "备份存档";
            btnBackup.Click += new EventHandler(btnBackup_Click);
            Controls.Add(btnBackup);

            chkTopMost = new CheckBox();
            chkTopMost.Bounds = new Rectangle(400, 34, 100, 22);
            chkTopMost.Text = "窗口置顶";
            chkTopMost.CheckedChanged += new EventHandler(chkTopMost_CheckedChanged);
            Controls.Add(chkTopMost);

            GroupBox gb1 = new GroupBox();
            gb1.Text = "货币与等级";
            gb1.Bounds = new Rectangle(12, 62, 496, 90);
            Controls.Add(gb1);
            MakeLabel(gb1, 16, 22, 110, 22, "Shards（晶石）");
            numCrystals = MakeNum(gb1, 130, 20, 140, 0, 999999999, 0);
            MakeLabel(gb1, 290, 22, 40, 22, "等级");
            numLevel = MakeNum(gb1, 330, 20, 70, 1, 200, 1);
            btnLevelUp = new Button();
            btnLevelUp.Bounds = new Rectangle(406, 18, 80, 26);
            btnLevelUp.Text = "升一级";
            btnLevelUp.Click += new EventHandler(btnLevelUp_Click);
            gb1.Controls.Add(btnLevelUp);
            MakeLabel(gb1, 16, 52, 110, 22, "天赋点");
            numTalent = MakeNum(gb1, 130, 50, 140, 0, 99999, 0);
            lblXpInfo = new Label();
            lblXpInfo.Bounds = new Rectangle(290, 48, 196, 40);
            lblXpInfo.Text = "经验：-";
            lblXpInfo.ForeColor = Color.DimGray;
            gb1.Controls.Add(lblXpInfo);

            GroupBox gb2 = new GroupBox();
            gb2.Text = "属性（力量 / 敏捷 / 智力）";
            gb2.Bounds = new Rectangle(12, 156, 496, 76);
            Controls.Add(gb2);
            MakeLabel(gb2, 16, 22, 100, 22, "力量（红）");
            numRed = MakeNum(gb2, 120, 20, 110, 0, 65535, 0);
            MakeLabel(gb2, 16, 48, 100, 22, "敏捷（黄）");
            numYellow = MakeNum(gb2, 120, 46, 110, 0, 65535, 0);
            MakeLabel(gb2, 260, 22, 100, 22, "智力（蓝）");
            numBlue = MakeNum(gb2, 360, 20, 100, 0, 65535, 0);
            Label l2 = new Label();
            l2.Bounds = new Rectangle(260, 48, 200, 22);
            l2.Text = "范围 0 - 65535";
            l2.ForeColor = Color.DimGray;
            gb2.Controls.Add(l2);

            GroupBox gb3 = new GroupBox();
            gb3.Text = "生命与以太（应用修改 / 锁定）";
            gb3.Bounds = new Rectangle(12, 236, 496, 132);
            Controls.Add(gb3);
            MakeLabel(gb3, 16, 22, 90, 22, "最大生命");
            numMaxLife = MakeNum(gb3, 110, 20, 110, 1, 9999999, 1);
            MakeLabel(gb3, 240, 22, 90, 22, "当前生命");
            numLife = MakeNum(gb3, 330, 20, 110, 0, 9999999, 0);
            MakeLabel(gb3, 16, 50, 90, 22, "最大以太");
            numMaxAether = MakeNum(gb3, 110, 48, 110, 1, 9999999, 1);
            MakeLabel(gb3, 240, 50, 90, 22, "当前以太");
            numAether = MakeNum(gb3, 330, 48, 110, 0, 9999999, 0);
            btnFull = new Button();
            btnFull.Bounds = new Rectangle(16, 76, 110, 24);
            btnFull.Text = "回满血蓝";
            btnFull.Click += new EventHandler(btnFull_Click);
            gb3.Controls.Add(btnFull);
            chkLock = new CheckBox();
            chkLock.Bounds = new Rectangle(140, 78, 340, 22);
            chkLock.Text = "锁定血蓝与属性（补丁拦截 + 自动重应用）";
            chkLock.CheckedChanged += new EventHandler(chkLock_CheckedChanged);
            gb3.Controls.Add(chkLock);
            lblLockStatus = new Label();
            lblLockStatus.Bounds = new Rectangle(16, 108, 464, 20);
            lblLockStatus.Text = "锁定：未开启";
            lblLockStatus.ForeColor = Color.DimGray;
            gb3.Controls.Add(lblLockStatus);

            btnApply = new Button();
            btnApply.Bounds = new Rectangle(12, 372, 496, 34);
            btnApply.Text = "应用修改";
            btnApply.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            btnApply.Click += new EventHandler(btnApply_Click);
            Controls.Add(btnApply);

            // ── 以下为锁定功能区：灰色、禁用、无任何点击逻辑 ──────────────────
            GroupBox gb5 = MakeLockedBox("仓库/背包、商城与传送门", 12, 410, 496, 108);
            MakeLockedButton(gb5, 16, 20, 150, 26, "解锁仓库/背包");
            MakeLockedCheck(gb5, 176, 22, 130, "自动保持解锁");
            MakeLockedCheck(gb5, 312, 22, 176, "传送门令牌随时可用");
            MakeLabel(gb5, 16, 52, 80, 22, "商城信用点");
            MakeNum(gb5, 100, 50, 110, 0, 999999999, 0);
            MakeLockedButton(gb5, 220, 50, 100, 26, "设置信用点");
            MakeLabel(gb5, 16, 84, 464, 20, "页签：背包 - / 仓库 - / 货舱 -");

            GroupBox gbSkill = MakeLockedBox("钥匙与材料数量（技能 / 解密 / 传送门 / 基础元素）", 12, 522, 496, 122);
            string[] keyNames = new string[] { "技能钥匙数量", "解密钥匙数量", "传送门钥匙数量", "基础元素数量" };
            string[] keyButtons = new string[] { "设置技能钥匙", "设置解密钥匙", "设置传送门钥匙", "设置基础元素" };
            for (int i = 0; i < 4; i++)
            {
                int y = 15 + i * 26;
                MakeLabel(gbSkill, 16, y, 90, 22, keyNames[i]);
                MakeNum(gbSkill, 110, y - 1, 80, 1, 255, 99);
                MakeLockedButton(gbSkill, 200, y - 2, 110, 24, keyButtons[i]);
                MakeLabel(gbSkill, 318, y, 170, 22, "未设置");
            }

            GroupBox gbCore = MakeLockedBox("核心数量（可堆叠，需背包中至少有 1 个该核心）", 12, 648, 496, 76);
            MakeLabel(gbCore, 16, 20, 40, 22, "核心");
            ComboBox cmbCore = MakeLockedCombo(gbCore, 58, 18, 180, new object[] { "破损风暴核心", "破损火焰核心", "破损冰霜核心" });
            cmbCore.SelectedIndex = 0;
            MakeLabel(gbCore, 246, 20, 36, 22, "数量");
            MakeNum(gbCore, 284, 18, 70, 1, 255, 99);
            MakeLockedButton(gbCore, 362, 17, 118, 26, "设置核心数量");
            MakeLabel(gbCore, 16, 46, 464, 22, "未设置（设置后核心可在背包中堆叠，存档会保留堆叠数量）");

            GroupBox gb6 = MakeLockedBox("技能与伤害", 12, 728, 496, 72);
            MakeLockedCheck(gb6, 16, 18, 460, "技能无冷却（补丁：服务器 + 客户端）");
            MakeLabel(gb6, 16, 46, 70, 22, "伤害倍率");
            ComboBox cmbDamage = MakeLockedCombo(gb6, 90, 44, 110, new object[] { "关闭", "2 倍", "5 倍", "10 倍", "50 倍", "100 倍", "1000 倍", "一击必杀" });
            cmbDamage.SelectedIndex = 0;
            MakeLabel(gb6, 210, 46, 278, 22, "未开启（只对怪物生效）");

            GroupBox gb7 = MakeLockedBox("人物移动速度", 12, 804, 496, 48);
            int rx = 16;
            string[] speeds = new string[] { "关闭", "2 倍", "4 倍", "6 倍", "8 倍", "10 倍" };
            for (int i = 0; i < speeds.Length; i++)
            {
                int w = (i == speeds.Length - 1) ? 70 : 60;
                MakeLockedRadio(gb7, rx, 18, w, speeds[i], i == 0);
                rx += w + 4;
            }
            MakeLabel(gb7, 412, 18, 78, 20, "原速");

            GroupBox gb8 = MakeLockedBox("外观与特效", 12, 856, 496, 48);
            MakeLockedButton(gb8, 16, 14, 170, 26, "解锁全部外观与特效");
            MakeLabel(gb8, 194, 16, 294, 22, "未解锁");

            GroupBox gb9 = MakeLockedBox("掉落爆率", 12, 908, 496, 48);
            MakeLockedCheck(gb9, 16, 16, 200, "提升掉落爆率（物品/宝珠/碎片）");
            ComboBox cmbLoot = MakeLockedCombo(gb9, 220, 14, 70, new object[] { "2 倍", "5 倍", "10 倍" });
            cmbLoot.SelectedIndex = 1;
            MakeLabel(gb9, 300, 16, 188, 22, "未开启");

            GroupBox gbTalent = MakeLockedBox("天赋树", 12, 960, 496, 48);
            MakeLockedButton(gbTalent, 16, 14, 150, 26, "一键点亮全部天赋");
            MakeLabel(gbTalent, 176, 16, 310, 22, "未执行");

            // ── 解锁入口：加好友二维码（纯展示，不含任何锁定功能的实现代码）──────
            GroupBox gbUnlock = new GroupBox();
            gbUnlock.Text = "解锁全部功能 / Unlock All Features";
            gbUnlock.Bounds = new Rectangle(12, 1012, 496, 210);
            Controls.Add(gbUnlock);

            PictureBox picQr = new PictureBox();
            picQr.Bounds = new Rectangle(14, 22, 180, 180);
            picQr.SizeMode = PictureBoxSizeMode.Normal;
            picQr.BackColor = Color.White;
            picQr.Image = LoadUnlockQr();
            gbUnlock.Controls.Add(picQr);

            Label lblUnlock1 = new Label();
            lblUnlock1.Bounds = new Rectangle(206, 28, 284, 26);
            lblUnlock1.Text = "解锁全部功能可加好友";
            lblUnlock1.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
            lblUnlock1.ForeColor = Color.FromArgb(192, 0, 0);
            gbUnlock.Controls.Add(lblUnlock1);

            Label lblUnlock2 = new Label();
            lblUnlock2.Bounds = new Rectangle(206, 60, 284, 40);
            lblUnlock2.Text = "微信扫码添加好友，说明来意即可开通下方锁定功能。";
            lblUnlock2.ForeColor = Color.DimGray;
            gbUnlock.Controls.Add(lblUnlock2);

            Label lblUnlock3 = new Label();
            lblUnlock3.Bounds = new Rectangle(206, 106, 284, 44);
            lblUnlock3.Text = "Scan the QR code to add me on WeChat.\r\nAsk for the full-feature build.";
            lblUnlock3.ForeColor = Color.Gray;
            lblUnlock3.Font = new Font("Microsoft YaHei UI", 8F);
            gbUnlock.Controls.Add(lblUnlock3);

            lblHint = new Label();
            lblHint.Bounds = new Rectangle(12, 1232, 496, 36);
            lblHint.Text = "锁定版说明：仅“货币与等级 / 属性 / 生命与以太 / 应用修改”可用；下方灰色功能区为锁定状态，点击无响应。";
            lblHint.ForeColor = Color.DimGray;
            Controls.Add(lblHint);

            lblFooter = new Label();
            lblFooter.Bounds = new Rectangle(12, 1272, 496, 18);
            lblFooter.Text = "仅用于离线单机模式 · 数值修改会写入当前存档";
            lblFooter.ForeColor = Color.DimGray;
            Controls.Add(lblFooter);

            lblEdition = new Label();
            lblEdition.Bounds = new Rectangle(12, 1296, 496, 20);
            lblEdition.Text = "版本：v1.4 锁定版（Locked Edition） · 仅开放红圈内功能 · 底部可扫码解锁";
            lblEdition.ForeColor = Color.DimGray;
            Controls.Add(lblEdition);
        }

        GroupBox MakeLockedBox(string title, int x, int y, int w, int h)
        {
            GroupBox gb = new GroupBox();
            gb.Text = title + "（锁定 / Locked）";
            gb.Bounds = new Rectangle(x, y, w, h);
            gb.ForeColor = Color.Gray;
            Controls.Add(gb);
            Label tag = new Label();
            tag.Bounds = new Rectangle(w - 96, 1, 88, 18);
            tag.Text = "【不可用】";
            tag.TextAlign = ContentAlignment.MiddleRight;
            tag.ForeColor = Color.Gray;
            gb.Controls.Add(tag);
            gb.Enabled = false;
            return gb;
        }

        static Button MakeLockedButton(Control parent, int x, int y, int w, int h, string text)
        {
            Button b = new Button();
            b.Bounds = new Rectangle(x, y, w, h);
            b.Text = text;
            parent.Controls.Add(b);
            return b;
        }

        static CheckBox MakeLockedCheck(Control parent, int x, int y, int w, string text)
        {
            CheckBox c = new CheckBox();
            c.Bounds = new Rectangle(x, y, w, 22);
            c.Text = text;
            parent.Controls.Add(c);
            return c;
        }

        static RadioButton MakeLockedRadio(Control parent, int x, int y, int w, string text, bool isChecked)
        {
            RadioButton r = new RadioButton();
            r.Bounds = new Rectangle(x, y, w, 22);
            r.Text = text;
            r.Checked = isChecked;
            parent.Controls.Add(r);
            return r;
        }

        static ComboBox MakeLockedCombo(Control parent, int x, int y, int w, object[] items)
        {
            ComboBox cb = new ComboBox();
            cb.Bounds = new Rectangle(x, y, w, 24);
            cb.DropDownStyle = ComboBoxStyle.DropDownList;
            cb.Items.AddRange(items);
            parent.Controls.Add(cb);
            return cb;
        }

        static Label MakeLabel(Control parent, int x, int y, int w, int h, string text)
        {
            Label l = new Label();
            l.Bounds = new Rectangle(x, y, w, h);
            l.Text = text;
            l.TextAlign = ContentAlignment.MiddleLeft;
            parent.Controls.Add(l);
            return l;
        }

        static NumericUpDown MakeNum(Control parent, int x, int y, int w, decimal min, decimal max, decimal value)
        {
            NumericUpDown n = new NumericUpDown();
            n.Bounds = new Rectangle(x, y, w, 24);
            n.Minimum = min;
            n.Maximum = max;
            n.Value = value;
            n.ThousandsSeparator = false;
            parent.Controls.Add(n);
            return n;
        }

        static decimal Clamp(int v, decimal min, decimal max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        void SetStatus(string text, Color color)
        {
            lblStatus.Text = "状态：" + text;
            lblStatus.ForeColor = color;
        }

        void SetLockStatus(string text)
        {
            lblLockStatus.Text = text;
        }

        void MainForm_Shown(object sender, EventArgs e)
        {
            RefreshConnection();
        }

        void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            try { lockTimer.Stop(); } catch { }
            try { if (clientPatcher != null) { clientPatcher.Dispose(); clientPatcher = null; } } catch { }
            try { if (conn != null) { conn.Dispose(); conn = null; } } catch { }
        }

        void chkTopMost_CheckedChanged(object sender, EventArgs e)
        {
            TopMost = chkTopMost.Checked;
        }

        void btnRefresh_Click(object sender, EventArgs e)
        {
            RefreshConnection();
        }

        void RefreshConnection()
        {
            try
            {
                if (conn != null) { conn.Dispose(); conn = null; }
                lastStatsAddr = 0;
                List<ProcInfo> procs = ServerConnection.FindServerProcesses();
                if (procs.Count == 0)
                {
                    SetStatus("未找到游戏服务器进程：请先启动游戏并进入世界。", Color.DarkRed);
                    return;
                }
                string lastErr = "";
                foreach (ProcInfo pi in procs)
                {
                    try
                    {
                        ServerConnection c = new ServerConnection();
                        c.Connect(pi.Pid, pi.CommandLine);
                        conn = c;
                        break;
                    }
                    catch (Exception ex)
                    {
                        lastErr = ex.Message;
                    }
                }
                if (conn == null)
                {
                    SetStatus("连接失败：" + lastErr, Color.DarkRed);
                    return;
                }
                StatsValues v = conn.ReadValues();
                if (chkLock.Checked)
                    UpdateXpInfo((int)numLevel.Value);
                else
                    PopulateUi(v);
                lastStatsAddr = conn.StatsAddr;
                SetStatus(string.Format("已连接：服务器 PID {0}，角色等级 {1}，Shards {2}", conn.Pid, v.Level, v.Crystals), Color.DarkGreen);
                if (chkLock.Checked)
                {
                    try { conn.ApplyLockPatches(); } catch { }
                    lockCount = 0;
                    EnsureAttributePatch();
                    SetLockStatus("锁定中（硬锁定）：已重新连接，等待下一次应用。");
                }
            }
            catch (Exception ex)
            {
                SetStatus("连接失败：" + ex.Message, Color.DarkRed);
            }
        }

        void PopulateUi(StatsValues v)
        {
            numCrystals.Value = Clamp(v.Crystals, numCrystals.Minimum, numCrystals.Maximum);
            numLevel.Value = Clamp(v.Level, numLevel.Minimum, numLevel.Maximum);
            numTalent.Value = Clamp(v.TalentPoints, numTalent.Minimum, numTalent.Maximum);
            numRed.Value = Clamp(v.Red, numRed.Minimum, numRed.Maximum);
            numYellow.Value = Clamp(v.Yellow, numYellow.Minimum, numYellow.Maximum);
            numBlue.Value = Clamp(v.Blue, numBlue.Minimum, numBlue.Maximum);
            numMaxLife.Value = Clamp(v.MaxLife, numMaxLife.Minimum, numMaxLife.Maximum);
            numLife.Value = Clamp(v.Life, numLife.Minimum, numLife.Maximum);
            numMaxAether.Value = Clamp(v.MaxAether, numMaxAether.Minimum, numMaxAether.Maximum);
            numAether.Value = Clamp(v.Aether, numAether.Minimum, numAether.Maximum);
            lblXpInfo.Text = string.Format("总经验：{0}\r\n升级所需：{1}", v.Experience, v.CurrentLevelGap);
        }

        void UpdateXpInfo(int level)
        {
            int[] table = (conn != null && conn.XpTable != null) ? conn.XpTable : ServerConnection.DefaultXpTable;
            if (level < 1) return;
            int exp, gap;
            ServerConnection.GetLevelXp(table, level, out exp, out gap);
            lblXpInfo.Text = string.Format("总经验：{0}\r\n升级所需：{1}", exp, gap);
        }

        void btnLevelUp_Click(object sender, EventArgs e)
        {
            if (conn == null)
            {
                RefreshConnection();
                if (conn == null) return;
            }
            try
            {
                StatsValues v = conn.ReadValues();
                int next = v.Level + 1;
                if (next > (int)numLevel.Maximum) next = (int)numLevel.Maximum;
                numLevel.Value = next;
                string msg;
                bool ok = conn.Apply(
                    (int)numCrystals.Value,
                    next,
                    (int)numTalent.Value,
                    (int)numRed.Value,
                    (int)numYellow.Value,
                    (int)numBlue.Value,
                    (int)numMaxLife.Value,
                    (int)numLife.Value,
                    (int)numMaxAether.Value,
                    (int)numAether.Value,
                    out msg);
                if (ok)
                {
                    EnsureAttributePatch();
                    UpdateXpInfo(next);
                    lastStatsAddr = conn.StatsAddr;
                    SetStatus("已升到 " + next + " 级。", Color.DarkGreen);
                }
                else
                {
                    SetStatus("升级失败：" + msg, Color.DarkRed);
                }
            }
            catch (Exception ex)
            {
                SetStatus("升级失败：" + ex.Message, Color.DarkRed);
            }
        }

        void btnApply_Click(object sender, EventArgs e)
        {
            if (conn == null)
            {
                RefreshConnection();
                if (conn == null) return;
            }
            try
            {
                if (numLife.Value > numMaxLife.Value) numLife.Value = numMaxLife.Value;
                if (numAether.Value > numMaxAether.Value) numAether.Value = numMaxAether.Value;
                string msg;
                bool ok = conn.Apply(
                    (int)numCrystals.Value,
                    (int)numLevel.Value,
                    (int)numTalent.Value,
                    (int)numRed.Value,
                    (int)numYellow.Value,
                    (int)numBlue.Value,
                    (int)numMaxLife.Value,
                    (int)numLife.Value,
                    (int)numMaxAether.Value,
                    (int)numAether.Value,
                    out msg);
                if (ok)
                {
                    EnsureAttributePatch();
                    UpdateXpInfo((int)numLevel.Value);
                    lastStatsAddr = conn.StatsAddr;
                    SetStatus("修改已应用并同步到客户端（属性公式已接管，面板数值不再被游戏重算覆盖）。", Color.DarkGreen);
                }
                else
                {
                    SetStatus("应用失败：" + msg, Color.DarkRed);
                }
            }
            catch (Exception ex)
            {
                SetStatus("应用失败：" + ex.Message, Color.DarkRed);
            }
        }

        void btnFull_Click(object sender, EventArgs e)
        {
            numLife.Value = numMaxLife.Value;
            numAether.Value = numMaxAether.Value;
            if (conn != null) btnApply_Click(sender, e);
        }

        void btnBackup_Click(object sender, EventArgs e)
        {
            try
            {
                string savePath = FindSavePath();
                if (savePath == null)
                {
                    MessageBox.Show(this, "未找到存档文件 save_data.json。", "备份存档", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                string backup = savePath + ".bak_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                File.Copy(savePath, backup, false);
                MessageBox.Show(this, "存档已备份到：\r\n" + backup, "备份存档", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "备份失败：" + ex.Message, "备份存档", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        string FindSavePath()
        {
            string savePath = null;
            if (conn != null && !string.IsNullOrEmpty(conn.SteamUser))
            {
                savePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @"AppData\LocalLow\CRG AB\Crystalfall\Saves\" + conn.SteamUser + @"\save_data.json");
            }
            if (savePath == null || !File.Exists(savePath))
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @"AppData\LocalLow\CRG AB\Crystalfall\Saves");
                if (Directory.Exists(root))
                {
                    string[] files = Directory.GetFiles(root, "save_data.json", SearchOption.AllDirectories);
                    DateTime best = DateTime.MinValue;
                    foreach (string f in files)
                    {
                        DateTime t = File.GetLastWriteTime(f);
                        if (t > best) { best = t; savePath = f; }
                    }
                }
            }
            if (savePath != null && File.Exists(savePath)) return savePath;
            return null;
        }

        void chkLock_CheckedChanged(object sender, EventArgs e)
        {
            if (chkLock.Checked)
            {
                if (numLife.Value > numMaxLife.Value) numLife.Value = numMaxLife.Value;
                if (numAether.Value > numMaxAether.Value) numAether.Value = numMaxAether.Value;
                lockCount = 0;
                if (conn != null)
                {
                    try { conn.ApplyLockPatches(); } catch { }
                }
                EnsureAttributePatch();
                lockTimer.Start();
                SetLockStatus("锁定已开启：仅锁定玩家自身血蓝（怪物可正常受伤），每 0.8 秒重新应用。");
            }
            else
            {
                if (conn != null)
                {
                    try { conn.RestoreLockPatches(); } catch { }
                }
                RestoreAttributePatchAll();
                SetLockStatus("锁定：未开启");
                lockTimer.Stop();
            }
        }

        void EnsureAttributePatch()
        {
            int red = (int)numRed.Value, yellow = (int)numYellow.Value, blue = (int)numBlue.Value;
            if (conn != null)
            {
                try { conn.ApplyAttributePatch(red, yellow, blue); } catch { }
            }
            try
            {
                if (clientPatcher == null || clientPatcher.Handle == IntPtr.Zero || !IsProcessAlive(clientPatcher.Pid))
                {
                    if (clientPatcher != null) { try { clientPatcher.Dispose(); } catch { } clientPatcher = null; }
                    ClientPatcher cp = new ClientPatcher();
                    if (cp.Open()) clientPatcher = cp;
                    else cp.Dispose();
                }
                if (clientPatcher != null) clientPatcher.ApplyAttributePatch(red, yellow, blue);
            }
            catch { }
        }

        void RestoreAttributePatchAll()
        {
            if (conn != null) { try { conn.RestoreAttributePatch(); } catch { } }
            if (clientPatcher != null) { try { clientPatcher.RestoreAttributePatch(); } catch { } }
        }

        static bool IsProcessAlive(int pid)
        {
            try
            {
                Process p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch { return false; }
        }

        void LockTimer_Tick(object sender, EventArgs e)
        {
            if (lockBusy) return;
            lockBusy = true;
            try
            {
                if (conn != null && !IsProcessAlive(conn.Pid))
                {
                    try { conn.Dispose(); } catch { }
                    conn = null;
                    lastStatsAddr = 0;
                }
                if (conn != null && !conn.IsValidStats(conn.StatsAddr) && DateTime.Now >= nextConnCheck)
                {
                    nextConnCheck = DateTime.Now.AddSeconds(3);
                    if (!conn.Rescan())
                    {
                        try { conn.Dispose(); } catch { }
                        conn = null;
                        lastStatsAddr = 0;
                    }
                }
                if (conn == null)
                {
                    if (DateTime.Now < nextReconnectTime) return;
                    List<ProcInfo> procs = ServerConnection.FindServerProcesses();
                    if (procs.Count == 0)
                    {
                        nextReconnectTime = DateTime.Now.AddSeconds(2);
                        if (chkLock.Checked) SetLockStatus("锁定中：未找到游戏服务器进程，等待中...");
                        return;
                    }
                    foreach (ProcInfo pi in procs)
                    {
                        try
                        {
                            ServerConnection c = new ServerConnection();
                            c.Connect(pi.Pid, pi.CommandLine);
                            conn = c;
                            lastStatsAddr = 0;
                            lockCount = 0;
                            break;
                        }
                        catch { }
                    }
                    if (conn == null)
                    {
                        nextReconnectTime = DateTime.Now.AddSeconds(2);
                        if (chkLock.Checked) SetLockStatus("锁定中：等待游戏服务器...");
                        return;
                    }
                    try
                    {
                        StatsValues v = conn.ReadValues();
                        SetStatus(string.Format("已连接：服务器 PID {0}，角色等级 {1}，Shards {2}", conn.Pid, v.Level, v.Crystals), Color.DarkGreen);
                    }
                    catch { }
                }
                if (chkLock.Checked)
                {
                    conn.ApplyLockPatches();
                    EnsureAttributePatch();
                    string msg;
                    bool ok = conn.ApplyLock(
                        (int)numRed.Value, (int)numYellow.Value, (int)numBlue.Value,
                        (int)numMaxLife.Value, (int)numLife.Value,
                        (int)numMaxAether.Value, (int)numAether.Value,
                        out msg);
                    if (ok)
                    {
                        lockCount++;
                        if (conn.StatsAddr != lastStatsAddr)
                        {
                            lastStatsAddr = conn.StatsAddr;
                            try
                            {
                                StatsValues v = conn.ReadValues();
                                SetStatus(string.Format("已连接：服务器 PID {0}，角色等级 {1}，Shards {2}", conn.Pid, v.Level, v.Crystals), Color.DarkGreen);
                            }
                            catch { }
                        }
                        if (lockCount == 1 || lockCount % 10 == 0)
                            SetLockStatus(string.Format("锁定中（硬锁定）：已重新应用 {0} 次。", lockCount));
                    }
                    else
                    {
                        SetLockStatus("锁定中：" + msg);
                    }
                }
            }
            catch (Exception)
            {
                if (chkLock.Checked) SetLockStatus("锁定中：连接异常，稍后重试。");
                try { if (conn != null) { conn.Dispose(); conn = null; } } catch { }
            }
            finally { lockBusy = false; }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
