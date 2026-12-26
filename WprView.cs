using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace XiaoXiDeltaGC
{
    internal sealed class WprView : Panel
    {
        private readonly float _dpi;
        private readonly WprController _controller;
        private readonly Action<WprReport, string> _onReportReady;
        private readonly Action<string> _setGlobalStatus;
        private readonly Action _onStateChanged;

        private readonly RoundedCardPanel _heroCard;
        private readonly Label _lblHeroTitle;
        private readonly StatusPillLabel _pillState;
        private readonly StatusPillLabel _pillHotkey;
        private readonly StatusPillLabel _pillCaptureSize;
        private readonly SegmentedControl _modeSeg;
        private readonly ComboBox _cboDuration;
        private readonly FlatButton _btnStart, _btnStop, _btnCancel, _btnOpen, _btnOpenDir, _btnChangeDir, _btnClean;
        private readonly Label _lblStatus, _lblSaveDir;
        private readonly CheckBox _chkDeleteAfter;
        private readonly int[] _durationPresets = { 45, 120, 300, 600, 0 };
        private string _lastVisibleEtlPath;

        private readonly RoundedCardPanel[] _cards = new RoundedCardPanel[6];
        private readonly Label[] _cardTitles = new Label[6];
        private readonly StatusPillLabel[] _cardPills = new StatusPillLabel[6];
        private readonly Label[] _cardValues = new Label[6];
        private readonly Label[] _cardSubs = new Label[6];

        private readonly SegmentedControl _detailTabs;
        private readonly FlatButton _btnCopyMd;
        private readonly RoundedCardPanel _pnlDetailWrap;
        private readonly TextBox _txtFindings;
        private readonly DarkListView _lvProcesses;
        private readonly DarkListView _lvDpcLocks;
        private readonly DarkListView _lvCorrelations;

        private WprReport _report;
        private bool _simpleMode = true;
        private bool _busy;

        public WprView(
            float dpiScale,
            WprController wpr,
            Action<WprReport, string> onReport,
            Action<string> setGlobalStatus,
            Action onStateChanged)
        {
            _dpi = Math.Max(1.0f, dpiScale);
            _controller = wpr;
            _onReportReady = onReport;
            _setGlobalStatus = setGlobalStatus;
            _onStateChanged = onStateChanged;

            BackColor = Theme.BgDark;
            AllowDrop = true;

            // ===== 1. Hero Control Card (matching OverviewView RoundedCardPanel style) =====
            _heroCard = new RoundedCardPanel
            {
                FillColor = Theme.CardBg,
                CornerRadius = 11,
                LeftAccentColor = Theme.AccentCyan
            };

            _lblHeroTitle = new Label
            {
                Text = "系统级 WPR 内核监测",
                ForeColor = Theme.TextPrimary,
                BackColor = Color.Transparent,
                Font = new Font("Microsoft YaHei UI", 10.2f, FontStyle.Bold),
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _pillState = new StatusPillLabel();
            _pillState.SetStatus("空闲待命", Theme.TextSecondary);

            _pillHotkey = new StatusPillLabel();
            _pillHotkey.SetStatus("热键 " + _controller.HotkeyText, Theme.AccentCyan);

            _pillCaptureSize = new StatusPillLabel();
            _pillCaptureSize.SetStatus("临时占用 0.0 MB", Theme.TextSecondary);

            _modeSeg = new SegmentedControl();
            _modeSeg.SetItems("不限时回溯（推荐·0写盘）", "文件录制（自选时长）");
            _modeSeg.SelectedIndex = 0;
            _modeSeg.SelectedIndexChanged += delegate { UpdateDurationVisibility(); LayoutAll(); };

            _cboDuration = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.BtnNeutral,
                ForeColor = Theme.TextPrimary,
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
                Visible = false
            };
            _cboDuration.Items.AddRange(new object[] { "45 秒", "2 分钟", "5 分钟", "10 分钟", "手动停止（不限时）" });
            _cboDuration.SelectedIndex = 1; // default 2 min

            _btnStart = MakePrimaryButton("开始 WPR 监测", Theme.AccentCyan, Theme.AccentCyanHover, Color.FromArgb(10, 15, 22));
            _btnStop = MakePrimaryButton("保存并分析", Theme.WarnAmber, Color.FromArgb(217, 119, 6), Color.FromArgb(18, 12, 5));
            _btnStop.Visible = false;
            _btnCancel = MakePrimaryButton("取消录制", Theme.DangerRed, Color.FromArgb(220, 38, 38), Color.White);
            _btnCancel.Visible = false;
            _btnOpen = MakeNeutralButton("打开 .etl");
            _btnOpenDir = MakeNeutralButton("打开目录");
            _btnChangeDir = MakeNeutralButton("改存位置");
            _btnClean = MakeNeutralButton("清理临时");

            _lblStatus = new Label
            {
                Text = BuildIdleHint(),
                ForeColor = Theme.TextSecondary,
                BackColor = Color.Transparent,
                Font = new Font("Microsoft YaHei UI", 8.3f),
                AutoEllipsis = true,
                UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _chkDeleteAfter = new CheckBox
            {
                Text = "分析完自动删临时 .etl（取消勾选即可保留查看）",
                Checked = _controller.AutoDeleteAfterParse,
                AutoSize = true,
                ForeColor = Theme.TextMuted,
                BackColor = Theme.CardBg,
                Font = new Font("Microsoft YaHei UI", 8.0f)
            };
            _chkDeleteAfter.CheckedChanged += delegate { _controller.SetAutoDeleteAfterParse(_chkDeleteAfter.Checked); };

            _lblSaveDir = new Label
            {
                Text = "保存目录：" + _controller.CaptureDirectory,
                ForeColor = Theme.TextMuted,
                BackColor = Color.Transparent,
                Font = new Font("Microsoft YaHei UI", 7.9f),
                AutoEllipsis = true,
                UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleRight
            };

            _heroCard.Controls.AddRange(new Control[]
            {
                _lblHeroTitle, _pillState, _pillHotkey, _pillCaptureSize,
                _modeSeg, _cboDuration, _btnStart, _btnStop, _btnCancel, _btnOpen, _btnOpenDir, _btnChangeDir, _btnClean,
                _lblStatus, _chkDeleteAfter, _lblSaveDir
            });
            Controls.Add(_heroCard);

            // ===== 2. 6 Health KPI Cards (2x3 RoundedCardPanel + StatusPillLabel) =====
            string[] titles =
            {
                "显卡驱动抢锁 / nvpcf.sys",
                "硬件驱动 DPC / ISR 延迟",
                "CPU 核心分布 / 锁核状态",
                "后台 CPU & 显卡偷吃榜",
                "异常线程挂起 (wr=5)",
                "游戏日志卡顿联动"
            };
            int[] targetTabs = { 2, 2, 0, 1, 0, 3 };
            for (int i = 0; i < _cards.Length; i++)
            {
                int tabTarget = targetTabs[i];
                var card = new RoundedCardPanel
                {
                    FillColor = Theme.CardBg,
                    CornerRadius = 10,
                    TopAccentColor = Theme.CardBorder,
                    Cursor = Cursors.Hand
                };
                var title = new Label
                {
                    Text = titles[i],
                    ForeColor = Theme.TextSecondary,
                    BackColor = Color.Transparent,
                    Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
                    AutoEllipsis = true,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand
                };
                var pill = new StatusPillLabel { Cursor = Cursors.Hand };
                pill.SetStatus("待测", Theme.TextMuted);
                var val = new Label
                {
                    Text = "等待分析",
                    ForeColor = Theme.TextPrimary,
                    BackColor = Color.Transparent,
                    Font = new Font("Microsoft YaHei UI", 10.6f, FontStyle.Bold),
                    AutoEllipsis = true,
                    UseMnemonic = false,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand
                };
                var sub = new Label
                {
                    Text = "点击上方开始录制，或拖入 .etl 文件",
                    ForeColor = Theme.TextMuted,
                    BackColor = Color.Transparent,
                    Font = new Font("Microsoft YaHei UI", 7.9f),
                    AutoEllipsis = true,
                    UseMnemonic = false,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand
                };

                EventHandler jump = delegate
                {
                    if (_detailTabs.SelectedIndex != tabTarget)
                        _detailTabs.SelectedIndex = tabTarget;
                    SwitchDetailTab(tabTarget);
                };
                card.Click += jump;
                title.Click += jump;
                pill.Click += jump;
                val.Click += jump;
                sub.Click += jump;

                card.Controls.AddRange(new Control[] { title, pill, val, sub });
                _cards[i] = card;
                _cardTitles[i] = title;
                _cardPills[i] = pill;
                _cardValues[i] = val;
                _cardSubs[i] = sub;
                Controls.Add(card);
            }

            // ===== 3. Bottom Detail Section (SegmentedControl + Copy Button + RoundedCardPanel) =====
            _detailTabs = new SegmentedControl();
            _detailTabs.SetItems("结论与操作建议", "后台进程耗核榜", "DPC 与驱动锁明细", "日志卡顿联动");
            _detailTabs.SelectedIndex = 0;
            _detailTabs.SelectedIndexChanged += delegate { SwitchDetailTab(_detailTabs.SelectedIndex); };
            Controls.Add(_detailTabs);

            _btnCopyMd = MakeNeutralButton("复制 WPR 报告");
            _btnCopyMd.Click += delegate { CopyReportMarkdown(); };
            Controls.Add(_btnCopyMd);

            _pnlDetailWrap = new RoundedCardPanel
            {
                FillColor = Theme.CardBg,
                CornerRadius = 9,
                Padding = new Padding(S(4))
            };

            _txtFindings = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill,
                BackColor = Theme.CardBg,
                ForeColor = Theme.TextPrimary,
                Font = new Font("Microsoft YaHei UI", 8.9f),
                Text = BuildEmptyGuideText()
            };
            UxThemeHelper.ApplyDarkScrollbars(_txtFindings);

            _lvProcesses = CreateDarkListView();
            _lvProcesses.Columns.Add("进程名", S(190));
            _lvProcesses.Columns.Add("PID", S(68));
            _lvProcesses.Columns.Add("CPU 耗时(ms)", S(105));
            _lvProcesses.Columns.Add("单核占比", S(84));
            _lvProcesses.Columns.Add("显卡驱动采样", S(106));
            _lvProcesses.Columns.Add("说明 / 建议", S(320));
            _lvProcesses.Visible = false;

            _lvDpcLocks = CreateDarkListView();
            _lvDpcLocks.Columns.Add("类型", S(100));
            _lvDpcLocks.Columns.Add("驱动 / 根因", S(200));
            _lvDpcLocks.Columns.Add("次数 / 时间戳", S(130));
            _lvDpcLocks.Columns.Add("最长耗时(ms)", S(105));
            _lvDpcLocks.Columns.Add("详细说明", S(340));
            _lvDpcLocks.Visible = false;

            _lvCorrelations = CreateDarkListView();
            _lvCorrelations.Columns.Add("时间戳", S(115));
            _lvCorrelations.Columns.Add("日志卡顿(ms)", S(100));
            _lvCorrelations.Columns.Add("WPR 系统层归因", S(340));
            _lvCorrelations.Columns.Add("底层证据", S(310));
            _lvCorrelations.Visible = false;

            _pnlDetailWrap.Controls.AddRange(new Control[] { _txtFindings, _lvProcesses, _lvDpcLocks, _lvCorrelations });
            Controls.Add(_pnlDetailWrap);

            // ===== Events =====
            _btnStart.Click += delegate { StartRecording(); };
            _btnStop.Click += delegate { StopRecording(); };
            _btnCancel.Click += delegate { CancelRecording(); };
            _btnOpen.Click += delegate { OpenExternalEtl(); };
            _btnOpenDir.Click += delegate { OpenSavedFolder(); };
            _btnChangeDir.Click += delegate { ChangeCaptureDirectory(); };
            _btnClean.Click += delegate
            {
                int n = _controller.CleanCaptures();
                string msg = n > 0 ? ("已清理 " + n + " 个临时 .etl 文件") : "当前没有待清理的临时 .etl";
                RefreshControls(msg);
                NotifyGlobalStatus(msg);
            };

            _controller.StatusChanged += OnControllerStatus;
            _controller.CaptureReady += delegate(string p) { ParseFile(p, true); };

            DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && Path.GetExtension(files[0]).Equals(".etl", StringComparison.OrdinalIgnoreCase))
                    ParseFile(files[0], false); // External file: NEVER auto-delete!
            };

            Resize += delegate { LayoutAll(); };
        }

        private int S(int px) { return (int)Math.Round(px * _dpi); }

        private string BuildIdleHint()
        {
            if (_modeSeg != null && _modeSeg.SelectedIndex == 1)
                return "文件录制模式：可自选 45 秒–10 分钟或「手动停止（不限时）」，剩余磁盘 <5 GB 自动保护停止";
            return "内存回溯模式支持不限时挂机（0 写盘，行车记录仪机制），进局卡顿时按 " + _controller.HotkeyText + " 立即抓拍最近 30–60 秒";
        }

        private string BuildEmptyGuideText()
        {
            string hk = _controller.HotkeyText;
            return "尚未载入 WPR 追踪记录。\r\n\r\n"
                + "模式一：不限时回溯（推荐·0写盘，类似行车记录仪）\r\n"
                + "1. 点「开始 WPR 监测」后可一直挂机打整局游戏（无时间上限、0 写盘、内存封顶 576 MB）；\r\n"
                + "2. 游戏里刚出现抽帧/大卡时，直接按 " + hk + "（不弹 UAC、不切屏），自动保存往前倒推 30–60 秒并完成 6 项深度归因。\r\n\r\n"
                + "模式二：文件录制（自选时长 / 手动停止不限时）\r\n"
                + "• 可选 45 秒 / 2 分钟 / 5 分钟 / 10 分钟 / 手动停止（不限时），建议先点「改存位置」改到空间充足的 D 盘；\r\n"
                + "• 录制中若目标盘或系统临时盘剩余空间低于 5 GB，会自动触发防爆盘保护并安全保存。\r\n\r\n"
                + "查看保存的 .etl：取消勾选「分析完自动删临时 .etl」后，点击「打开目录」即可直接定位到 .etl 文件。";
        }

        private void UpdateDurationVisibility()
        {
            bool fileMode = (_modeSeg.SelectedIndex == 1);
            _cboDuration.Visible = fileMode;
            if (!_controller.IsRecording && !_busy && _report == null)
                _lblStatus.Text = BuildIdleHint();
        }

        private int SelectedDurationSeconds()
        {
            int idx = _cboDuration.SelectedIndex;
            if (idx < 0 || idx >= _durationPresets.Length) return 120;
            return _durationPresets[idx];
        }

        private void OpenSavedFolder()
        {
            try
            {
                _controller.OpenCaptureLocation(_lastVisibleEtlPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), "打开目录失败：" + ex.Message, "WPR 监测", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ChangeCaptureDirectory()
        {
            if (_controller.IsRecording)
            {
                MessageBox.Show(FindForm(), "录制进行中无法修改保存目录，请先停止或取消录制。", "WPR 监测", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择 WPR .etl 文件保存目录（文件模式长时录制建议选空间充足的 D 盘/E 盘）";
                dlg.SelectedPath = _controller.CaptureDirectory;
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog(FindForm()) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                {
                    try
                    {
                        _controller.SetCaptureDirectory(dlg.SelectedPath);
                        _lblSaveDir.Text = "保存目录：" + _controller.CaptureDirectory;
                        RefreshControls("已将 WPR 保存目录修改为：" + _controller.CaptureDirectory);
                        NotifyGlobalStatus("WPR 保存目录已更改：" + _controller.CaptureDirectory);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(FindForm(), "设置保存目录失败：" + ex.Message, "WPR 监测", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
        }

        private FlatButton MakePrimaryButton(string text, Color bg, Color hover, Color fg)
        {
            return new FlatButton
            {
                Text = text,
                NormalColor = bg,
                HoverColor = hover,
                ForeColor = fg,
                BorderColor = Color.Transparent,
                HoverBorderColor = Color.Transparent,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
                CornerRadius = 7
            };
        }

        private FlatButton MakeNeutralButton(string text)
        {
            return new FlatButton
            {
                Text = text,
                NormalColor = Theme.BtnNeutral,
                HoverColor = Theme.BtnNeutralHover,
                BorderColor = Theme.BorderStrong,
                HoverBorderColor = Theme.AccentCyan,
                ForeColor = Theme.TextPrimary,
                Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Bold),
                CornerRadius = 7
            };
        }

        private DarkListView CreateDarkListView()
        {
            DarkListView lv = new DarkListView
            {
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill,
                BackColor = Theme.CardBg,
                ForeColor = Theme.TextPrimary,
                Font = new Font("Microsoft YaHei UI", 8.5f)
            };
            lv.SetDpiRowHeight(_dpi);
            return lv;
        }

        private void SwitchDetailTab(int idx)
        {
            _txtFindings.Visible = (idx == 0);
            _lvProcesses.Visible = (idx == 1);
            _lvDpcLocks.Visible = (idx == 2);
            _lvCorrelations.Visible = (idx == 3);
        }

        public void SetSimpleMode(bool simple)
        {
            if (_simpleMode == simple) return;
            _simpleMode = simple;
            if (_report != null)
                RenderFindingsText(_report);
            else
                _txtFindings.Text = BuildEmptyGuideText();
        }

        public void SyncHotkeyText()
        {
            if (IsDisposed) return;
            _pillHotkey.SetStatus("热键 " + _controller.HotkeyText, Theme.AccentCyan);
            if (_report == null)
            {
                _txtFindings.Text = BuildEmptyGuideText();
                if (!_controller.IsRecording && !_busy)
                    _lblStatus.Text = BuildIdleHint();
            }
            LayoutAll();
        }

        public void LayoutAll()
        {
            int padX = S(18);
            int topY = S(12);
            int w = Math.Max(S(640), ClientSize.Width - padX * 2);

            // ===== 1. Hero Control Card =====
            int heroH = S(126);
            _heroCard.SetBounds(padX, topY, w, heroH);

            int inX = S(16);
            int inW = w - inX * 2;

            // Row 1: Title + State Pill + Right-aligned Hotkey & CaptureSize Pills
            int r1Y = S(12);
            int titleW = S(178);
            _lblHeroTitle.SetBounds(inX, r1Y, titleW, S(24));
            _pillState.Location = new Point(inX + titleW + S(6), r1Y + (S(24) - _pillState.Height) / 2);

            int capW = _pillCaptureSize.Width;
            int hkW = _pillHotkey.Width;
            _pillCaptureSize.Location = new Point(w - inX - capW, r1Y + (S(24) - _pillCaptureSize.Height) / 2);
            _pillHotkey.Location = new Point(_pillCaptureSize.Left - S(8) - hkW, r1Y + (S(24) - _pillHotkey.Height) / 2);

            // Row 2: Mode SegmentedControl + Duration ComboBox (File mode) + Primary Action + Right-aligned Utility Buttons
            int r2Y = S(44);
            int btnH = S(32);
            int rightGap = S(6);
            int cleanW = S(74);
            int chgW = S(74);
            int dirW = S(74);
            int openW = S(76);
            _btnClean.SetBounds(w - inX - cleanW, r2Y, cleanW, btnH);
            _btnChangeDir.SetBounds(_btnClean.Left - rightGap - chgW, r2Y, chgW, btnH);
            _btnOpenDir.SetBounds(_btnChangeDir.Left - rightGap - dirW, r2Y, dirW, btnH);
            _btnOpen.SetBounds(_btnOpenDir.Left - rightGap - openW, r2Y, openW, btnH);

            int leftAvail = Math.Max(S(360), _btnOpen.Left - inX - S(10));
            bool fileMode = (_modeSeg.SelectedIndex == 1);
            int durW = fileMode ? S(132) : 0;
            int durGap = fileMode ? S(6) : 0;

            if (_controller.IsRecording)
            {
                int stopW = S(96);
                int cancelW = S(74);
                int modeW = Math.Max(S(160), Math.Min(S(260), leftAvail - durW - durGap - stopW - cancelW - S(12)));
                _modeSeg.SetBounds(inX, r2Y, modeW, btnH);
                int cx = inX + modeW + S(6);
                if (fileMode)
                {
                    _cboDuration.SetBounds(cx, r2Y + S(3), durW, S(26));
                    cx += durW + S(6);
                }
                _btnStop.SetBounds(cx, r2Y, stopW, btnH);
                _btnCancel.SetBounds(_btnStop.Right + S(6), r2Y, cancelW, btnH);
            }
            else
            {
                int startW = S(114);
                int modeW = Math.Max(S(180), Math.Min(S(280), leftAvail - durW - durGap - startW - S(8)));
                _modeSeg.SetBounds(inX, r2Y, modeW, btnH);
                int cx = inX + modeW + S(6);
                if (fileMode)
                {
                    _cboDuration.SetBounds(cx, r2Y + S(3), durW, S(26));
                    cx += durW + S(6);
                }
                _btnStart.SetBounds(cx, r2Y, startW, btnH);
            }

            // Row 3 & 4: Status line + Auto-delete checkbox + Save dir label
            _lblStatus.SetBounds(inX, S(82), inW, S(18));
            int chkW = Math.Min(S(310), inW / 2);
            _chkDeleteAfter.SetBounds(inX, S(102), chkW, S(20));
            _lblSaveDir.SetBounds(inX + chkW + S(8), S(102), Math.Max(S(120), inW - chkW - S(8)), S(20));

            // ===== 2. 6 Health KPI Cards (2x3) =====
            int cardTop = topY + heroH + S(12);
            int cardGap = S(10);
            int cardW = (w - cardGap * 2) / 3;
            int cardH = S(82);
            for (int i = 0; i < _cards.Length; i++)
            {
                int row = i / 3, col = i % 3;
                _cards[i].SetBounds(padX + col * (cardW + cardGap), cardTop + row * (cardH + cardGap), cardW, cardH);

                int cInX = S(13);
                int pillW = _cardPills[i].Width;
                _cardPills[i].Location = new Point(cardW - cInX - pillW, S(10));
                _cardTitles[i].SetBounds(cInX, S(9), Math.Max(40, _cardPills[i].Left - cInX - S(6)), S(20));
                _cardValues[i].SetBounds(cInX, S(31), Math.Max(40, cardW - cInX * 2), S(24));
                _cardSubs[i].SetBounds(cInX, S(56), Math.Max(40, cardW - cInX * 2), S(18));
            }

            // ===== 3. Bottom Detail Section =====
            int tabTop = cardTop + cardH * 2 + cardGap + S(12);
            int copyW = S(116);
            int tabH = S(30);
            _btnCopyMd.SetBounds(padX + w - copyW, tabTop, copyW, tabH);
            _detailTabs.SetBounds(padX, tabTop, Math.Min(S(500), Math.Max(S(260), w - copyW - S(12))), tabH);

            int bodyTop = tabTop + tabH + S(8);
            int bodyH = Math.Max(S(140), ClientSize.Height - bodyTop - S(12));
            _pnlDetailWrap.SetBounds(padX, bodyTop, w, bodyH);
        }

        private void SetCard(int idx, string badgeText, string value, string sub, Color accent)
        {
            _cards[idx].TopAccentColor = accent;
            _cardPills[idx].SetStatus(badgeText, accent);
            _cardValues[idx].Text = value;
            _cardValues[idx].ForeColor = (accent == Theme.CardBorder || accent == Theme.TextMuted) ? Theme.TextPrimary : accent;
            _cardSubs[idx].Text = sub;
            _cards[idx].Invalidate();
        }

        public void UpdateReport(WprReport r)
        {
            _report = r;
            if (r == null) return;

            // Card 0: GPU Lock / nvpcf.sys
            if (r.NvpcfDetected && (r.RenderLockWaitCount > 0 || r.NvKernelHoldMaxMs >= 15.0))
                SetCard(0, "严重", string.Format("nvpcf.sys 持锁 {0:F1} ms", r.NvKernelHoldMaxMs), string.Format("爆发 {0} 次 · 阻塞渲染 {1} 次", r.NvKernelHoldBurstCount, r.RenderLockWaitCount), Theme.DangerRed);
            else if (r.RenderLockWaitCount > 0 || r.NvKernelHoldBurstCount >= 3)
                SetCard(0, "警惕", string.Format("nvlddmkm 持锁 {0:F1} ms", Math.Max(r.NvKernelHoldMaxMs, r.RenderLockWaitMaxMs)), string.Format("爆发 {0} 次 · 渲染等待 {1} 次", r.NvKernelHoldBurstCount, r.RenderLockWaitCount), Theme.WarnAmber);
            else
                SetCard(0, "正常", "无 RM 锁阻塞", r.ExternalNvCallerCount > 0 ? string.Format("外部采样：{0} ({1}次)", r.TopExternalNvCaller, r.ExternalNvCallerCount) : "未检出明显显卡锁抢占", Theme.AccentGreen);

            // Card 1: DPC / ISR
            if (r.DpcRawEventCount == 0)
                SetCard(1, "无样本", "未采集 DPC", "建议使用本工具内置 Profile", Theme.TextMuted);
            else
            {
                bool bad = (r.GlobalMaxDpcMs >= 2.0 || r.TotalCountGe1Ms >= 10);
                bool warn = (!bad && r.GlobalMaxDpcMs >= 1.0);
                Color c = bad ? Theme.DangerRed : (warn ? Theme.WarnAmber : Theme.AccentGreen);
                string b = bad ? "偏高" : (warn ? "注意" : "正常");
                string topD = r.DpcDrivers.Count > 0 ? r.DpcDrivers[0].Driver : "-";
                SetCard(1, b, string.Format("最长 {0:F3} ms", r.GlobalMaxDpcMs), string.Format("Top: {0} · ≥1ms {1} 次", topD, r.TotalCountGe1Ms), c);
            }

            // Card 2: CPU Core Affinity
            if (r.GamePid == 0)
                SetCard(2, "未进局", "未检测到游戏", string.Format("全系统 {0} 逻辑核", r.LogicalCoreCount), Theme.TextMuted);
            else if (r.SevereCoreStarvation)
                SetCard(2, "严重", string.Format("仅用 {0}/{1} 核", r.GameActiveCoreCount, r.LogicalCoreCount), "严重缺核，请检查亲和性规则", Theme.DangerRed);
            else if (r.HalfCpuHardPinned)
                SetCard(2, "警惕", "半数核心硬锁", r.ProcessLassoRunning ? "检测到 Process Lasso，建议改 CPU Sets" : "另一半核心 0 调度", Theme.WarnAmber);
            else
                SetCard(2, "正常", string.Format("{0}/{1} 核均衡", r.GameActiveCoreCount, r.LogicalCoreCount), string.Format("PID {0} 调度分布正常", r.GamePid), Theme.AccentGreen);

            // Card 3: Background CPU Hogs
            if (r.Processes.Count == 0)
                SetCard(3, "安静", "无后台抢占", "系统后台非常安静", Theme.AccentGreen);
            else
            {
                WprProcessCpuStat p0 = r.Processes[0];
                bool warn = p0.CpuCorePercent >= 15.0;
                SetCard(3, warn ? "偏高" : "正常", string.Format("{0} ({1:F1}%)", p0.ProcessName, p0.CpuCorePercent), string.Format("消耗 {0:F0} ms · 共统计 Top {1}", p0.CpuMs, r.Processes.Count), warn ? Theme.WarnAmber : Theme.AccentGreen);
            }

            // Card 4: wr=5 Suspensions
            if (r.SuspendClusters.Count == 0)
                SetCard(4, "正常", "0 次挂起", "未检出游戏线程被强制挂起", Theme.AccentGreen);
            else
            {
                int ext = r.SuspendClusters.Count(x => !x.StartupOrSecurity);
                double maxS = r.SuspendClusters.Max(x => x.DurationMs);
                if (ext == 0)
                    SetCard(4, "冷启动", string.Format("启动检查 {0} 次", r.SuspendClusters.Count), string.Format("约 {0:F1} ms · 正常现象，勿动反作弊", maxS), Theme.AccentCyan);
                else
                    SetCard(4, "异常", string.Format("外部挂起 {0} 次", ext), string.Format("最长 {0:F1} ms · 需排查外部限流", maxS), Theme.DangerRed);
            }

            // Card 5: Log Correlation
            if (r.TotalJankCount == 0)
                SetCard(5, "纯系统", "未关联日志", "载入 DeltaForce.log 可自动联动卡顿点", Theme.TextMuted);
            else
                SetCard(5, "已联动", string.Format("覆盖 {0} / {1} 次", r.MatchedJankCount, r.TotalJankCount), "已同步回写至「卡顿排查」逐次明细", Theme.AccentCyan);

            // Update hero pill & accent
            int sevCnt = r.Findings.Count(f => f.Severity == "Severe");
            int warnCnt = r.Findings.Count(f => f.Severity == "Warning");
            if (!_controller.IsRecording && !_busy)
            {
                if (sevCnt > 0)
                {
                    _pillState.SetStatus("检出严重项", Theme.DangerRed);
                    _heroCard.LeftAccentColor = Theme.DangerRed;
                }
                else if (warnCnt > 0)
                {
                    _pillState.SetStatus("检出注意项", Theme.WarnAmber);
                    _heroCard.LeftAccentColor = Theme.WarnAmber;
                }
                else
                {
                    _pillState.SetStatus("系统正常", Theme.AccentGreen);
                    _heroCard.LeftAccentColor = Theme.AccentGreen;
                }
                _heroCard.Invalidate();
            }

            // Tab 0: Findings & Advice
            RenderFindingsText(r);

            // Tab 1: Background Processes
            _lvProcesses.BeginUpdate();
            _lvProcesses.Items.Clear();
            foreach (WprProcessCpuStat p in r.Processes)
            {
                ListViewItem it = new ListViewItem(p.ProcessName);
                it.SubItems.Add(p.Pid.ToString());
                it.SubItems.Add(p.CpuMs.ToString("F1"));
                it.SubItems.Add(p.CpuCorePercent.ToString("F1") + "%");
                it.SubItems.Add(p.GpuDriverSamples > 0 ? (p.GpuDriverSamples + (p.UsesNvApiOrNvml ? " (NVAPI)" : "")) : "0");
                it.SubItems.Add(p.Note ?? "");
                if (p.CpuCorePercent >= 15.0 || p.GpuDriverSamples >= 20) it.ForeColor = Theme.WarnAmber;
                _lvProcesses.Items.Add(it);
            }
            _lvProcesses.EndUpdate();

            // Tab 2: DPC & GPU Locks
            _lvDpcLocks.BeginUpdate();
            _lvDpcLocks.Items.Clear();
            foreach (WprGpuLockEvent lk in r.GpuLocks.Take(40))
            {
                ListViewItem it = new ListViewItem(lk.IsNvpcf ? "nvpcf 抢锁" : (lk.Type == "RenderLockWait" ? "渲染锁等待" : "NV 持锁"));
                it.SubItems.Add(lk.IsNvpcf ? "nvpcf.sys → nvlddmkm.sys" : (lk.Driver ?? "nvlddmkm.sys"));
                it.SubItems.Add(lk.Timestamp.ToString("HH:mm:ss.fff"));
                it.SubItems.Add(lk.DurationMs.ToString("F2"));
                it.SubItems.Add(string.Format("PID {0} / T{1}{2}", lk.ProcessId, lk.ThreadId, lk.WakerThreadId > 0 ? (" (唤醒者 System:T" + lk.WakerThreadId + ")") : ""));
                it.ForeColor = lk.IsNvpcf ? Theme.DangerRed : Theme.WarnAmber;
                _lvDpcLocks.Items.Add(it);
            }
            foreach (WprDpcDriverStat d in r.DpcDrivers.Take(20))
            {
                ListViewItem it = new ListViewItem("DPC/ISR 汇总");
                it.SubItems.Add(d.Driver);
                it.SubItems.Add(d.Count.ToString("N0") + " 次");
                it.SubItems.Add(d.MaxMs.ToString("F3"));
                it.SubItems.Add(string.Format("累计 {0:F2} ms | ≥0.5ms: {1} | ≥1ms: {2} | ≥2ms: {3}", d.TotalMs, d.CountGe05Ms, d.CountGe1Ms, d.CountGe2Ms));
                if (d.MaxMs >= 2.0) it.ForeColor = Theme.DangerRed;
                else if (d.MaxMs >= 1.0) it.ForeColor = Theme.WarnAmber;
                _lvDpcLocks.Items.Add(it);
            }
            _lvDpcLocks.EndUpdate();

            // Tab 3: Log Spike Correlations
            _lvCorrelations.BeginUpdate();
            _lvCorrelations.Items.Clear();
            foreach (WprSpikeCorrelation c in r.Correlations)
            {
                ListViewItem it = new ListViewItem(c.Timestamp.ToString("HH:mm:ss.fff"));
                it.SubItems.Add(c.JankMs.ToString("F1"));
                it.SubItems.Add(c.Attribution);
                it.SubItems.Add(c.Detail ?? "");
                if (c.Attribution.IndexOf("nvpcf", StringComparison.OrdinalIgnoreCase) >= 0) it.ForeColor = Theme.DangerRed;
                else if (c.Attribution.IndexOf("阻塞", StringComparison.OrdinalIgnoreCase) >= 0 || c.Attribution.IndexOf("尖刺", StringComparison.OrdinalIgnoreCase) >= 0) it.ForeColor = Theme.WarnAmber;
                _lvCorrelations.Items.Add(it);
            }
            _lvCorrelations.EndUpdate();

            LayoutAll();
        }

        private void RenderFindingsText(WprReport r)
        {
            StringBuilder sb = new StringBuilder();
            if (_simpleMode)
            {
                sb.AppendLine(string.Format("【大白话体检结论】 采集区间 {0} — {1}（共 {2:F1} 秒，{3:N0} 条系统事件）",
                    r.TraceStartLocal.ToString("HH:mm:ss"), r.TraceEndLocal.ToString("HH:mm:ss"), r.AnalysisDurationSec, r.EventCount));
                sb.AppendLine(new string('─', 64));
                var actionable = r.Findings
                    .Where(f => f.Severity == "Severe" || f.Severity == "Warning")
                    .OrderBy(f => f.Severity == "Severe" ? 0 : 1)
                    .ToList();
                if (actionable.Count == 0)
                {
                    sb.AppendLine("🟢 本次系统底层监测未发现明显异常（显卡驱动抢锁、DPC 延迟、锁核与后台抢占均正常）。");
                    sb.AppendLine();
                }
                else
                {
                    sb.AppendLine(string.Format("发现 {0} 项需要优先处理的系统层问题（按影响程度排序）：", actionable.Count));
                    sb.AppendLine();
                    int idx = 1;
                    foreach (WprFinding f in actionable)
                    {
                        string tag = f.Severity == "Severe" ? "[严重]" : "[注意]";
                        sb.AppendLine(string.Format("{0}. {1} {2}", idx++, tag, f.Title));
                        sb.AppendLine("   现象：" + f.Summary);
                        if (!string.IsNullOrEmpty(f.Recommendation))
                            sb.AppendLine("   怎么做：" + f.Recommendation);
                        sb.AppendLine();
                    }
                }
                var others = r.Findings.Where(f => f.Severity != "Severe" && f.Severity != "Warning").ToList();
                if (others.Count > 0)
                {
                    sb.AppendLine("【其他正常 / 提示项】");
                    foreach (WprFinding f in others)
                        sb.AppendLine("• " + f.Title + " — " + f.Summary);
                }
                sb.AppendLine();
                sb.AppendLine("提示：点击右上角切换「专业」模式，可查看完整 ETW 底层参数与全部驱动计数。");
            }
            else
            {
                sb.AppendLine(string.Format("【WPR 专业模式】 {0} — {1}（{2:F1}s） | ETW={3:N0} | DxgKrnl={4:N0} | PID={5} | 逻辑核={6} | 调度={7}",
                    r.TraceStartLocal.ToString("HH:mm:ss"), r.TraceEndLocal.ToString("HH:mm:ss"),
                    r.AnalysisDurationSec, r.EventCount, r.DxgEventCount,
                    r.GamePid == 0 ? "未运行" : r.GamePid.ToString(),
                    r.LogicalCoreCount, string.IsNullOrEmpty(r.GameCoreRangeText) ? "无样本" : r.GameCoreRangeText));
                sb.AppendLine(string.Format("RM 持锁：nvpcf={0} | System爆发={1}次(Max {2:F2}ms) | 渲染wr=27={3}次(Max {4:F2}ms) | 外部NV采样={5}({6})",
                    r.NvpcfDetected ? "命中" : "否", r.NvKernelHoldBurstCount, r.NvKernelHoldMaxMs,
                    r.RenderLockWaitCount, r.RenderLockWaitMaxMs, r.ExternalNvCallerCount, r.TopExternalNvCaller ?? "-"));
                sb.AppendLine(string.Format("DPC/ISR：原始事件={0:N0} | Max={1:F3}ms | ≥0.5ms={2} | ≥1.0ms={3} | ≥2.0ms={4}",
                    r.DpcRawEventCount, r.GlobalMaxDpcMs, r.TotalCountGe05Ms, r.TotalCountGe1Ms, r.TotalCountGe2Ms));
                sb.AppendLine(new string('─', 76));
                var orderedFindings = r.Findings.OrderBy(f => f.Severity == "Severe" ? 0 : f.Severity == "Warning" ? 1 : f.Severity == "Info" ? 2 : 3);
                foreach (WprFinding f in orderedFindings)
                {
                    string tag = f.Severity == "Severe" ? "[严重]" : f.Severity == "Warning" ? "[注意]" : f.Severity == "Good" ? "[正常]" : "[信息]";
                    sb.AppendLine(tag + " " + f.Title);
                    sb.AppendLine("    实测：" + f.Summary);
                    if (!string.IsNullOrEmpty(f.Recommendation))
                        sb.AppendLine("    建议：" + f.Recommendation);
                    sb.AppendLine();
                }
            }
            _txtFindings.Text = sb.ToString();
        }

        private void CopyReportMarkdown()
        {
            if (_report == null)
            {
                NotifyGlobalStatus("尚未生成 WPR 报告，请先录制或打开 .etl 文件");
                return;
            }
            try
            {
                Clipboard.SetText(_report.ToMarkdown());
                NotifyGlobalStatus("已复制 WPR 系统级诊断报告 (Markdown) 到剪贴板");
            }
            catch (Exception ex)
            {
                NotifyGlobalStatus("复制失败：" + ex.Message);
            }
        }

        public void OpenPath(string path) { ParseFile(path, false); }

        private void StartRecording()
        {
            try
            {
                bool fileMode = (_modeSeg.SelectedIndex == 1);
                int durSec = fileMode ? SelectedDurationSeconds() : 0;
                _controller.Start(fileMode, durSec);
                string msg;
                if (!fileMode)
                    msg = "内存环形缓冲不限时挂机录制中（0 写盘）· 游戏里卡顿时按 " + _controller.HotkeyText + " 立即抓拍";
                else if (durSec <= 0)
                    msg = "文件模式不限时录制中 · 剩余 <5 GB 自动保护停止，随时按 " + _controller.HotkeyText + " 或点「保存并分析」";
                else
                    msg = string.Format("文件模式定时录制中（{0}）· 可随时提前按 {1} 停止并分析", _cboDuration.Text, _controller.HotkeyText);
                RefreshControls(msg);
                NotifyStateChanged();
            }
            catch (OperationCanceledException ex)
            {
                RefreshControls(BuildIdleHint());
                MessageBox.Show(FindForm(), ex.Message, "WPR 监测", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                RefreshControls("启动失败：" + ex.Message);
                MessageBox.Show(FindForm(), "无法启动 WPR 监测：" + ex.Message, "WPR 监测", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void StopRecording()
        {
            try
            {
                _lblStatus.Text = "正在落盘保存 ETL（请稍候数秒）…";
                _pillState.SetStatus("落盘中", Theme.WarnAmber);
                _heroCard.LeftAccentColor = Theme.WarnAmber;
                _heroCard.Invalidate();
                NotifyGlobalStatus("正在保存 WPR 内核追踪...");
                Task.Run(delegate
                {
                    try { _controller.StopAndAnalyze(); }
                    catch (Exception ex)
                    {
                        try { if (!IsDisposed) BeginInvoke((Action)delegate { RefreshControls("保存失败：" + ex.Message); MessageBox.Show(FindForm(), ex.Message, "WPR 监测", MessageBoxButtons.OK, MessageBoxIcon.Warning); }); } catch { }
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), "保存 ETL 失败：" + ex.Message, "WPR 监测", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void CancelRecording()
        {
            try
            {
                _controller.Cancel();
                RefreshControls("已取消 WPR 录制（未生成文件）");
                NotifyGlobalStatus("已取消 WPR 录制");
                NotifyStateChanged();
            }
            catch (Exception ex)
            {
                RefreshControls("取消异常：" + ex.Message);
            }
        }

        private void OpenExternalEtl()
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "ETW Trace (*.etl)|*.etl", CheckFileExists = true })
            {
                if (d.ShowDialog(FindForm()) == DialogResult.OK)
                    ParseFile(d.FileName, false); // External file: NEVER auto-delete!
            }
        }

        private void ParseFile(string path, bool isTempCapture)
        {
            if (_busy) return;
            _busy = true;
            try
            {
                if (!IsDisposed) BeginInvoke((Action)delegate
                {
                    _pillState.SetStatus("解析中", Theme.AccentCyan);
                    _heroCard.LeftAccentColor = Theme.AccentCyan;
                    _heroCard.Invalidate();
                    _lblStatus.Text = "正在解析 ETL：" + Path.GetFileName(path) + "…";
                    NotifyGlobalStatus("正在解析 WPR 文件：" + Path.GetFileName(path));
                });
            }
            catch { }

            Task.Run(delegate
            {
                try
                {
                    WprReport r = EtlParser.Parse(path, CancellationToken.None, delegate(int pc)
                    {
                        try { if (!IsDisposed) BeginInvoke((Action)delegate { _lblStatus.Text = "正在解析 ETL (" + pc + "%)…"; }); } catch { }
                    });
                    _controller.SaveReportCache(r);
                    try
                    {
                        if (!IsDisposed) BeginInvoke((Action)delegate
                        {
                            if (_onReportReady != null) _onReportReady(r, path);
                            UpdateReport(r);
                            _controller.MarkComplete();
                            bool deleted = false;
                            if (isTempCapture && _chkDeleteAfter.Checked && _controller.IsManagedCapture(path))
                            {
                                try { File.Delete(path); deleted = true; } catch { }
                            }
                            _lastVisibleEtlPath = deleted ? null : path;
                            string tail = deleted
                                ? "（临时 .etl 已自动清理，取消勾选自动删除即可保留查看）"
                                : ("（已保留：" + Path.GetFileName(path) + "，点「打开目录」可直接定位）");
                            RefreshControls(string.Format("分析完成 · {0:N0} 条事件{1}", r.EventCount, tail));
                            NotifyStateChanged();
                        });
                    }
                    catch { }
                }
                catch (Exception ex)
                {
                    try
                    {
                        if (!IsDisposed) BeginInvoke((Action)delegate
                        {
                            _controller.MarkComplete();
                            _pillState.SetStatus("解析失败", Theme.DangerRed);
                            _heroCard.LeftAccentColor = Theme.DangerRed;
                            _heroCard.Invalidate();
                            RefreshControls("ETL 解析失败：" + ex.Message);
                            NotifyGlobalStatus("WPR 解析失败：" + ex.Message);
                            NotifyStateChanged();
                        });
                    }
                    catch { }
                }
                finally { _busy = false; }
            });
        }

        private void OnControllerStatus(string value)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate
                {
                    string display = value;
                    if (value == "idle") display = BuildIdleHint();
                    else if (value == "recording_memory") display = "内存环形缓冲不限时挂机录制中（0 写盘）· 卡顿时按 " + _controller.HotkeyText;
                    else if (value == "recording_file") display = "文件录制中…";
                    else if (value == "saving") display = "正在落盘保存 ETL…";
                    else if (value == "parsing") display = "正在解析 ETL…";
                    RefreshControls(display);
                    NotifyStateChanged();
                });
            }
            catch { }
        }

        private void RefreshControls(string statusMsg)
        {
            bool rec = _controller.IsRecording;
            _modeSeg.Enabled = !rec;
            _cboDuration.Enabled = !rec;
            _btnChangeDir.Enabled = !rec;
            _btnStart.Visible = !rec;
            _btnStop.Visible = rec;
            _btnCancel.Visible = rec;
            _lblSaveDir.Text = "保存目录：" + _controller.CaptureDirectory;

            if (rec)
            {
                _pillState.SetStatus("录制中", Theme.WarnAmber);
                _heroCard.LeftAccentColor = Theme.WarnAmber;
            }
            else if (!_busy && _report == null)
            {
                _pillState.SetStatus("空闲待命", Theme.TextSecondary);
                _heroCard.LeftAccentColor = Theme.AccentCyan;
            }
            _heroCard.Invalidate();

            _pillHotkey.SetStatus("热键 " + _controller.HotkeyText, Theme.AccentCyan);
            _pillCaptureSize.SetStatus(string.Format("临时占用 {0:F1} MB", _controller.CaptureBytes() / 1048576.0), Theme.TextSecondary);
            if (!string.IsNullOrEmpty(statusMsg)) _lblStatus.Text = statusMsg;
            LayoutAll();
        }

        private void NotifyGlobalStatus(string msg)
        {
            if (_setGlobalStatus != null && !string.IsNullOrEmpty(msg)) _setGlobalStatus(msg);
        }

        private void NotifyStateChanged()
        {
            if (_onStateChanged != null) _onStateChanged();
        }
    }
}
