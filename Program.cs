using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AlwaysOnTopKeeper
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    internal sealed class MainForm : Form
    {
        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TOOLWINDOW = 0x00000080L;
        private const long WS_EX_TOPMOST = 0x00000008L;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private static readonly IntPtr HwndTopmost = new IntPtr(-1);
        private static readonly IntPtr HwndNotTopmost = new IntPtr(-2);

        private readonly ComboBox _windowList;
        private readonly Button _refreshButton;
        private readonly Button _pinButton;
        private readonly Button _unpinButton;
        private readonly Label _statusLabel;
        private readonly ToolTip _statusToolTip;
        private readonly NotifyIcon _notifyIcon;
        private readonly ToolStripMenuItem _trayPinItem;
        private readonly ToolStripMenuItem _trayUnpinItem;
        private readonly Timer _maintenanceTimer;

        private WindowEntry _target;
        private bool _isPinned;
        private bool _targetWasAlreadyTopmost;
        private bool _isExiting;
        private bool _hasShownTrayHint;

        public MainForm()
        {
            Text = "窗口置顶助手";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(510, 210);
            AutoScaleMode = AutoScaleMode.Dpi;

            var titleLabel = new Label
            {
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                Location = new Point(18, 18),
                Text = "选择一个需要始终显示在其他应用上方的窗口"
            };

            var descriptionLabel = new Label
            {
                AutoSize = false,
                Location = new Point(18, 46),
                Size = new Size(470, 38),
                Text = "置顶不会抢走键盘或鼠标焦点；你仍可正常操作其他应用。关闭本窗口会缩到通知区域。"
            };

            _windowList = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(18, 92),
                Size = new Size(365, 26),
                DisplayMember = "DisplayName"
            };
            _windowList.SelectedIndexChanged += delegate { UpdateUiState(); };

            _refreshButton = new Button
            {
                Location = new Point(393, 90),
                Size = new Size(96, 30),
                Text = "刷新列表"
            };
            _refreshButton.Click += delegate { RefreshWindowList(); };

            _pinButton = new Button
            {
                Location = new Point(18, 135),
                Size = new Size(150, 33),
                Text = "置顶选中的窗口"
            };
            _pinButton.Click += delegate { PinSelectedWindow(); };

            _unpinButton = new Button
            {
                Location = new Point(178, 135),
                Size = new Size(110, 33),
                Text = "取消置顶"
            };
            _unpinButton.Click += delegate { UnpinTarget(); };

            _statusLabel = new Label
            {
                AutoEllipsis = true,
                Location = new Point(18, 181),
                Size = new Size(470, 21),
                Text = "正在读取可用窗口…"
            };
            _statusToolTip = new ToolTip();

            Controls.Add(titleLabel);
            Controls.Add(descriptionLabel);
            Controls.Add(_windowList);
            Controls.Add(_refreshButton);
            Controls.Add(_pinButton);
            Controls.Add(_unpinButton);
            Controls.Add(_statusLabel);

            _trayPinItem = new ToolStripMenuItem("置顶选中的窗口", null, delegate { PinSelectedWindow(); });
            _trayUnpinItem = new ToolStripMenuItem("取消置顶", null, delegate { UnpinTarget(); });
            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("显示控制面板", null, delegate { ShowControlPanel(); });
            trayMenu.Items.Add("刷新窗口列表", null, delegate { RefreshWindowList(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(_trayPinItem);
            trayMenu.Items.Add(_trayUnpinItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出（并取消置顶）", null, delegate { ExitApplication(); });

            _notifyIcon = new NotifyIcon
            {
                ContextMenuStrip = trayMenu,
                Icon = SystemIcons.Application,
                Text = "窗口置顶助手",
                Visible = true
            };
            _notifyIcon.DoubleClick += delegate { ShowControlPanel(); };

            _maintenanceTimer = new Timer { Interval = 1000 };
            _maintenanceTimer.Tick += MaintenanceTimerTick;
            _maintenanceTimer.Start();

            FormClosing += MainForm_FormClosing;
            Deactivate += delegate { TopMost = false; };
            RefreshWindowList();
        }

        private void RefreshWindowList()
        {
            IntPtr previousHandle = IntPtr.Zero;
            var selected = _windowList.SelectedItem as WindowEntry;
            if (selected != null)
            {
                previousHandle = selected.Handle;
            }

            var windows = EnumerateCandidateWindows();
            _windowList.BeginUpdate();
            _windowList.Items.Clear();
            foreach (var window in windows)
            {
                _windowList.Items.Add(window);
            }
            _windowList.EndUpdate();

            var selectionIndex = -1;
            for (var i = 0; i < _windowList.Items.Count; i++)
            {
                var item = (WindowEntry)_windowList.Items[i];
                if (item.Handle == previousHandle || (_target != null && item.Handle == _target.Handle))
                {
                    selectionIndex = i;
                    break;
                }
            }

            if (selectionIndex >= 0)
            {
                _windowList.SelectedIndex = selectionIndex;
            }
            else if (_windowList.Items.Count > 0)
            {
                _windowList.SelectedIndex = 0;
            }

            if (!_isPinned)
            {
                ShowStatus(windows.Count == 0 ? "没有找到可选择的应用窗口。" : "请选择窗口，然后点击“置顶选中的窗口”。");
            }

            UpdateUiState();
        }

        private void PinSelectedWindow()
        {
            var selected = _windowList.SelectedItem as WindowEntry;
            if (selected == null)
            {
                ShowStatus("请先从列表中选择一个应用窗口。");
                return;
            }

            if (!IsWindow(selected.Handle))
            {
                ShowStatus("这个窗口已经关闭或已重新创建，请刷新列表后重试。");
                RefreshWindowList();
                return;
            }

            if (_isPinned && _target != null && selected.Handle == _target.Handle)
            {
                if (SetTopmost(selected.Handle))
                {
                    ShowStatus("该窗口已在保持置顶：" + selected.DisplayName);
                }
                else
                {
                    ShowStatus("无法继续维持置顶。" + GetLastErrorSuffix());
                }
                return;
            }

            if (_isPinned && !UnpinTarget())
            {
                return;
            }

            _targetWasAlreadyTopmost = IsTopmost(selected.Handle);
            if (!SetTopmost(selected.Handle))
            {
                ShowStatus("无法置顶该窗口。若目标以管理员身份运行，请也以管理员身份启动本工具。" + GetLastErrorSuffix());
                return;
            }

            _target = selected;
            _isPinned = true;
            ShowStatus("已置顶：" + selected.DisplayName);
            UpdateUiState();
        }

        private bool UnpinTarget()
        {
            if (!_isPinned || _target == null)
            {
                return true;
            }

            var targetName = _target.DisplayName;
            if (!_targetWasAlreadyTopmost && IsWindow(_target.Handle) && !SetNotTopmost(_target.Handle))
            {
                ShowStatus("无法取消置顶。" + GetLastErrorSuffix());
                return false;
            }

            _isPinned = false;
            _target = null;
            _targetWasAlreadyTopmost = false;
            ShowStatus("已取消置顶：" + targetName);
            UpdateUiState();
            return true;
        }

        private void MaintenanceTimerTick(object sender, EventArgs e)
        {
            if (!_isPinned || _target == null)
            {
                return;
            }

            if (!IsWindow(_target.Handle))
            {
                var replacement = FindReplacementWindow(_target);
                if (replacement == null)
                {
                    _isPinned = false;
                    _target = null;
                    _targetWasAlreadyTopmost = false;
                    ShowStatus("目标窗口已关闭，已停止置顶。");
                    UpdateUiState();
                    return;
                }

                _target = replacement;
                _targetWasAlreadyTopmost = IsTopmost(replacement.Handle);
                ShowStatus("已发现重建的目标窗口，并继续保持置顶：" + replacement.DisplayName);
            }

            if (!SetTopmost(_target.Handle))
            {
                _isPinned = false;
                ShowStatus("无法继续维持置顶。若目标以管理员身份运行，请也以管理员身份启动本工具。" + GetLastErrorSuffix());
                UpdateUiState();
            }
        }

        private WindowEntry FindReplacementWindow(WindowEntry oldTarget)
        {
            var sameProcess = EnumerateCandidateWindows()
                .Where(window => window.ProcessId == oldTarget.ProcessId)
                .ToList();

            var sameTitle = sameProcess.FirstOrDefault(window => string.Equals(window.Title, oldTarget.Title, StringComparison.CurrentCultureIgnoreCase));
            return sameTitle ?? sameProcess.FirstOrDefault();
        }

        private void UpdateUiState()
        {
            var hasSelection = _windowList.SelectedItem is WindowEntry;
            _pinButton.Enabled = hasSelection;
            _unpinButton.Enabled = _isPinned;
            _trayPinItem.Enabled = hasSelection;
            _trayUnpinItem.Enabled = _isPinned;
            _trayPinItem.Text = _isPinned && _target != null ? "改为置顶其他窗口" : "置顶选中的窗口";
            SetTrayText(_isPinned && _target != null ? "置顶中：" + _target.ProcessName : "窗口置顶助手");
        }

        private void ShowControlPanel()
        {
            ShowInTaskbar = true;
            Show();
            WindowState = FormWindowState.Normal;
            TopMost = true;
            Activate();
            BringToFront();
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_isExiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                TopMost = false;
                Hide();
                ShowInTaskbar = false;
                if (!_hasShownTrayHint)
                {
                    _notifyIcon.ShowBalloonTip(2500, "窗口置顶助手", "程序仍在通知区域运行。右键图标可退出或取消置顶。", ToolTipIcon.Info);
                    _hasShownTrayHint = true;
                }
                return;
            }

            _maintenanceTimer.Stop();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }

        private void ExitApplication()
        {
            if (_isPinned)
            {
                UnpinTarget();
            }

            _isExiting = true;
            Close();
        }

        private void ShowStatus(string status)
        {
            _statusLabel.Text = status;
            _statusToolTip.SetToolTip(_statusLabel, status);
        }

        private void SetTrayText(string text)
        {
            const int maximumToolTipLength = 63;
            _notifyIcon.Text = text.Length <= maximumToolTipLength ? text : text.Substring(0, maximumToolTipLength);
        }

        private static string GetLastErrorSuffix()
        {
            var error = Marshal.GetLastWin32Error();
            return error == 0 ? string.Empty : "（系统错误 " + error + "）";
        }

        private static bool SetTopmost(IntPtr handle)
        {
            return SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        private static bool SetNotTopmost(IntPtr handle)
        {
            return SetWindowPos(handle, HwndNotTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        private static bool IsTopmost(IntPtr handle)
        {
            return (GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) != 0;
        }

        private static List<WindowEntry> EnumerateCandidateWindows()
        {
            var windows = new List<WindowEntry>();
            var shellWindow = GetShellWindow();
            var currentProcessId = (uint)Process.GetCurrentProcess().Id;

            EnumWindows(delegate(IntPtr handle, IntPtr lParam)
            {
                if (handle == shellWindow || !IsWindowVisible(handle) || GetWindow(handle, 4) != IntPtr.Zero)
                {
                    return true;
                }

                uint processId;
                GetWindowThreadProcessId(handle, out processId);
                if (processId == currentProcessId || processId == 0)
                {
                    return true;
                }

                if ((GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0)
                {
                    return true;
                }

                var titleLength = GetWindowTextLength(handle);
                if (titleLength == 0)
                {
                    return true;
                }

                var titleBuilder = new StringBuilder(titleLength + 1);
                GetWindowText(handle, titleBuilder, titleBuilder.Capacity);
                var title = titleBuilder.ToString().Trim();
                if (title.Length == 0)
                {
                    return true;
                }

                var processName = "未知进程";
                try
                {
                    using (var process = Process.GetProcessById((int)processId))
                    {
                        processName = process.ProcessName;
                    }
                }
                catch (ArgumentException)
                {
                    return true;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // 某些受保护进程不能读取名称，但窗口本身仍可以供用户选择。
                }

                windows.Add(new WindowEntry(handle, processId, processName, title));
                return true;
            }, IntPtr.Zero);

            return windows
                .OrderBy(window => window.ProcessName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(window => window.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static IntPtr GetWindowLongPtr(IntPtr handle, int index)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(handle, index) : GetWindowLong32(handle, index);
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc enumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr handle);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsWindow(IntPtr handle);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr handle, uint command);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
        private static extern IntPtr GetWindowLong32(IntPtr handle, int index);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr handle, int index);

        private delegate bool EnumWindowsProc(IntPtr handle, IntPtr lParam);
    }

    internal sealed class WindowEntry
    {
        public WindowEntry(IntPtr handle, uint processId, string processName, string title)
        {
            Handle = handle;
            ProcessId = processId;
            ProcessName = processName;
            Title = title;
        }

        public IntPtr Handle { get; private set; }

        public uint ProcessId { get; private set; }

        public string ProcessName { get; private set; }

        public string Title { get; private set; }

        public string DisplayName
        {
            get { return ProcessName + " — " + Title; }
        }
    }
}
