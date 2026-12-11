using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Unlock
{
    internal sealed class MainForm : Form
    {
        private readonly CliOptions _cli;
        private readonly PathTarget _target;
        private readonly ActionKind _action;

        private float _scale = 1f;
        private PictureBox _iconBox;
        private Label _nameLabel;
        private TextBox _pathLabel;
        private ListView _list;
        private Label _resultLabel;
        private Label _stageLabel;
        private TextBox _renameBox;
        private Button _actionButton;
        private Button _cancelButton;
        private ToolTip _toolTip;

        private UiSink _sink;
        private bool _finished;
        private bool _confirming;
        private int _preflightVersion;
        private string _confirmHint;
        private Icon _icon;

        public int ExitCode { get; private set; }

        public MainForm(CliOptions cli, PathTarget target)
        {
            _cli = cli;
            _target = target;
            _action = cli.Action;
            ExitCode = ExitCodes.StillLocked;

            Text = ActionTitle() + " — " + target.Name;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ShowIcon = true;
            BackColor = Theme.Background;
            ForeColor = Theme.Foreground;
            Font = Theme.UiFont(9f, FontStyle.Regular);
            KeyPreview = true;
            DoubleBuffered = true;

            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildControls();
        }

        private void BuildControls()
        {
            _toolTip = new ToolTip { AutoPopDelay = 15000 };

            _iconBox = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom };
            _icon = LoadIcon(_target.FullPath, _target.IsDirectory);
            if (_icon != null) _iconBox.Image = _icon.ToBitmap();

            _nameLabel = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                Font = Theme.UiFont(16f, FontStyle.Bold),
                ForeColor = Theme.Foreground,
                Text = _target.Name,
                UseMnemonic = false
            };

            _pathLabel = new TextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Background,
                ForeColor = Theme.Muted,
                Font = Theme.UiFont(9f, FontStyle.Regular),
                Text = _target.FullPath,
                TabStop = false,
                ShortcutsEnabled = true
            };
            _toolTip.SetToolTip(_pathLabel, _target.FullPath);

            _list = new ListView
            {
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                HideSelection = true,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Background,
                ForeColor = Theme.Foreground,
                OwnerDraw = true,
                ShowItemToolTips = true,
                Font = Theme.UiFont(9f, FontStyle.Regular)
            };
            _list.Columns.Add("进程", 150);
            _list.Columns.Add("PID", 56);
            _list.Columns.Add("会话", 46);
            _list.Columns.Add("状态", 96);
            _list.DrawColumnHeader += DrawColumnHeader;
            _list.DrawItem += delegate(object sender, DrawListViewItemEventArgs e) { e.DrawDefault = false; };
            _list.DrawSubItem += DrawSubItem;

            _stageLabel = new Label
            {
                AutoSize = false,
                AutoEllipsis = true,
                Font = Theme.UiFont(9f, FontStyle.Regular),
                ForeColor = Theme.Muted,
                Text = "正在准备…",
                UseMnemonic = false
            };

            _resultLabel = new Label
            {
                AutoSize = false,
                Font = Theme.UiFont(10f, FontStyle.Regular),
                ForeColor = Theme.Foreground,
                Text = "",
                UseMnemonic = false
            };

            _renameBox = new TextBox
            {
                Visible = false,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.Dark ? Color.FromArgb(45, 45, 45) : SystemColors.Window,
                ForeColor = Theme.Foreground,
                Font = Theme.UiFont(10f, FontStyle.Regular)
            };
            _renameBox.KeyDown += RenameKeyDown;

            _actionButton = new Button
            {
                FlatStyle = FlatStyle.Flat,
                Text = "停止",
                BackColor = Theme.Panel,
                ForeColor = Theme.Foreground,
                Font = Theme.UiFont(9f, FontStyle.Regular)
            };
            _actionButton.FlatAppearance.BorderColor = Theme.Border;
            _actionButton.FlatAppearance.MouseOverBackColor = Theme.Selection;
            _actionButton.Click += ActionButtonClick;

            _cancelButton = new Button
            {
                FlatStyle = FlatStyle.Flat,
                Text = "取消",
                Visible = false,
                BackColor = Theme.Panel,
                ForeColor = Theme.Foreground,
                Font = Theme.UiFont(9f, FontStyle.Regular)
            };
            _cancelButton.FlatAppearance.BorderColor = Theme.Border;
            _cancelButton.FlatAppearance.MouseOverBackColor = Theme.Selection;
            _cancelButton.Click += delegate
            {
                ExitCode = ExitCodes.Cancelled;
                Close();
            };

            Controls.Add(_iconBox);
            Controls.Add(_nameLabel);
            Controls.Add(_pathLabel);
            Controls.Add(_list);
            Controls.Add(_stageLabel);
            Controls.Add(_resultLabel);
            Controls.Add(_renameBox);
            Controls.Add(_actionButton);
            Controls.Add(_cancelButton);

            // 结果标签覆盖到按钮区域，按钮必须在最前
            _actionButton.BringToFront();
            _cancelButton.BringToFront();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _scale = Dpi.Factor(Handle);
            ApplyLayout();

            if (Theme.Dark)
            {
                int enabled = 1;
                NativeMethods.DwmSetWindowAttribute(
                    Handle, NativeMethods.DwmwaUseImmersiveDarkMode, ref enabled, 4);
            }
        }

        private void ApplyLayout()
        {
            int pad = S(18);
            int iconSize = S(28);

            ClientSize = new Size(S(420), S(330));
            SuspendLayout();

            _iconBox.SetBounds(pad, S(14), iconSize, iconSize);
            int textLeft = pad + iconSize + S(10);
            _nameLabel.SetBounds(textLeft, S(10), ClientSize.Width - textLeft - pad, S(30));
            _pathLabel.SetBounds(textLeft, S(42), ClientSize.Width - textLeft - pad, S(20));
            _list.SetBounds(pad, S(74), ClientSize.Width - pad * 2, S(166));
            _stageLabel.SetBounds(pad, S(242), ClientSize.Width - pad * 2, S(18));
            _resultLabel.SetBounds(pad, S(262), ClientSize.Width - pad * 2 - S(104), S(50));
            _renameBox.SetBounds(pad, S(266), ClientSize.Width - pad * 2 - S(104), S(24));
            _actionButton.SetBounds(ClientSize.Width - pad - S(92), S(264), S(92), S(32));
            _cancelButton.SetBounds(ClientSize.Width - pad - S(92) - S(8) - S(76), S(264), S(76), S(32));

            _list.Columns[0].Width = S(150);
            _list.Columns[1].Width = S(56);
            _list.Columns[2].Width = S(46);
            _list.Columns[3].Width = S(96);

            ResumeLayout();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            if (_action == ActionKind.Rename && string.IsNullOrEmpty(_cli.Dest))
            {
                ShowRenameInput();
                return;
            }

            if (_action == ActionKind.Delete
                || (_action == ActionKind.Move && string.IsNullOrEmpty(_cli.Dest)))
            {
                BeginConfirmation();
                return;
            }

            StartWork();
        }

        private void BeginConfirmation()
        {
            _confirming = true;
            _confirmHint = _action == ActionKind.Move
                ? "点「移动」选择目标文件夹"
                : "点「删除」执行，操作不可恢复";
            _stageLabel.Text = _confirmHint;
            _actionButton.Text = _action == ActionKind.Move ? "移动" : "删除";
            _cancelButton.Visible = true;
            _actionButton.Focus();
            StartPreflight();
        }

        private void ConfirmAction()
        {
            _confirming = false;
            _cancelButton.Visible = false;
            StopPreflight();

            if (_action == ActionKind.Move)
            {
                if (!PickFolder())
                {
                    // 放弃选目录：回到确认态，窗口不关
                    _confirming = true;
                    _cancelButton.Visible = true;
                    _actionButton.Text = "移动";
                    return;
                }
            }

            _actionButton.Text = "停止";
            StartWork();
        }

        /// <summary>确认态后台扫描占用方，只填表、不阻断按钮。</summary>
        private void StartPreflight()
        {
            int version = ++_preflightVersion;
            ScanTarget scanTarget = _target.IsDirectory
                ? ScanTarget.Directory_(_target.FullPath)
                : ScanTarget.File(_target.FullPath);
            TimeSpan timeout = _target.IsDirectory
                ? TimeSpan.FromSeconds(8)
                : TimeSpan.FromSeconds(5);

            var thread = new Thread(delegate()
            {
                try
                {
                    ScanResult result = HolderScanner.Scan(new[] { scanTarget }, timeout);
                    Post(delegate
                    {
                        if (version != _preflightVersion || !_confirming) return;
                        SetHolders(result.Holders);
                        _stageLabel.Text = (result.Holders.Count > 0
                            ? "占用方 " + result.Holders.Count + " 个 · "
                            : "未发现占用 · ") + _confirmHint;
                    });
                }
                catch
                {
                    // 预扫描失败不影响操作
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        private void StopPreflight()
        {
            _preflightVersion++;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                if (_finished)
                {
                    Close();
                }
                else if (_confirming)
                {
                    ExitCode = ExitCodes.Cancelled;
                    Close();
                }
                else if (_sink != null)
                {
                    _sink.Cancel();
                    _stageLabel.Text = "正在停止…";
                }
                else
                {
                    // 还在输入态（重命名 / 选目录），Esc 表示放弃
                    ExitCode = ExitCodes.Cancelled;
                    Close();
                }
                return true;
            }
            if (keyData == Keys.Enter && (_renameBox.Visible || _confirming))
            {
                if (_confirming) ConfirmAction();
                else CommitRename();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ActionButtonClick(object sender, EventArgs e)
        {
            if (_finished)
            {
                Close();
                return;
            }
            if (_confirming)
            {
                ConfirmAction();
                return;
            }
            if (_renameBox.Visible)
            {
                CommitRename();
                return;
            }
            if (_sink != null)
            {
                _sink.Cancel();
                _stageLabel.Text = "正在停止…";
                _actionButton.Enabled = false;
            }
        }

        private void RenameKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                CommitRename();
            }
        }

        private void ShowRenameInput()
        {
            _renameBox.Text = _target.Name;
            _renameBox.Visible = true;
            _renameBox.BringToFront();
            _actionButton.Text = "确定";
            _stageLabel.Text = "输入新名称，回车确认";
            _resultLabel.Text = "";
            _renameBox.Focus();

            int dot = _target.Name.LastIndexOf('.');
            int length = dot > 0 ? dot : _target.Name.Length;
            _renameBox.Select(0, length);
        }

        private void CommitRename()
        {
            string name = _renameBox.Text;
            string error;
            if (!NameValidator.Validate(name, out error))
            {
                _resultLabel.Text = error;
                _resultLabel.ForeColor = Theme.Danger;
                _renameBox.Focus();
                return;
            }

            _cli.Dest = name;
            _renameBox.Visible = false;
            _actionButton.Text = "停止";
            StartWork();
        }

        private bool PickFolder()
        {
            string initial = _target.IsDirectory ? _target.FullPath : _target.Parent;
            string picked = FolderPicker.Pick(Handle, initial, "把「" + _target.Name + "」移动到…");
            if (string.IsNullOrEmpty(picked)) return false;
            _cli.Dest = picked;
            return true;
        }

        private void StartWork()
        {
            _finished = false;
            _sink = new UiSink(this);
            _stageLabel.Text = "正在扫描占用方…";
            _actionButton.Text = "停止";
            _actionButton.Enabled = true;

            var worker = new Thread(delegate()
            {
                OpResult result;
                try
                {
                    result = new Engine(_sink).Run(_target, _action, _cli.Dest, _cli.AllowSystem);
                }
                catch (Exception ex)
                {
                    result = OpResult.Fail(ExitCodes.StillLocked, "执行异常: " + ex.Message);
                }
                Post(delegate { Finish(result); });
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void Finish(OpResult result)
        {
            _finished = true;
            ExitCode = result.ExitCode;
            _resultLabel.Text = result.Message;
            _resultLabel.ForeColor = result.Ok
                ? Theme.Foreground
                : (result.ExitCode == ExitCodes.Scheduled ? Theme.Muted : Theme.Danger);
            _stageLabel.Text = result.Ok ? "完成" : "未完成";
            _actionButton.Text = "关闭";
            _actionButton.Enabled = true;
            _cancelButton.Visible = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_sink != null) _sink.Cancel();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_icon != null) { _icon.Dispose(); _icon = null; }
                if (_toolTip != null) { _toolTip.Dispose(); _toolTip = null; }
            }
            base.Dispose(disposing);
        }

        private int S(int value)
        {
            return Dpi.Scale(_scale, value);
        }

        private string ActionTitle()
        {
            switch (_action)
            {
                case ActionKind.Move: return "强制移动";
                case ActionKind.Rename: return "强制重命名";
                default: return "强制删除";
            }
        }

        internal void Post(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(action);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void SetHolders(IList<Holder> holders)
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (Holder holder in holders)
            {
                var item = new ListViewItem(new[]
                {
                    string.IsNullOrEmpty(holder.ProcessName) ? "?" : holder.ProcessName,
                    holder.Pid.ToString(),
                    holder.SessionId >= 0 ? holder.SessionId.ToString() : "?",
                    "持有中"
                });
                item.Tag = holder.Pid;
                item.ToolTipText = string.IsNullOrEmpty(holder.ImagePath)
                    ? holder.Display
                    : holder.Display + Environment.NewLine + holder.ImagePath;
                item.ForeColor = holder.IsCriticalProcess ? Theme.Danger : Theme.Foreground;
                _list.Items.Add(item);
            }
            _list.EndUpdate();

            if (holders.Count > 0)
                _stageLabel.Text = holders.Count + " 个占用方";
        }

        private void SetHolderState(int pid, HolderState state)
        {
            foreach (ListViewItem item in _list.Items)
            {
                if (!(item.Tag is int) || (int)item.Tag != pid) continue;
                item.SubItems[3].Text = StateText(state);
                if (state == Unlock.HolderState.Terminated || state == Unlock.HolderState.Released)
                    item.ForeColor = Theme.Muted;
                else if (state == Unlock.HolderState.Failed)
                    item.ForeColor = Theme.Danger;
                item.EnsureVisible();
            }
        }

        private static string StateText(HolderState state)
        {
            switch (state)
            {
                case Unlock.HolderState.CloseRequested: return "请求关闭";
                case Unlock.HolderState.Terminated: return "已结束";
                case Unlock.HolderState.Released: return "已释放";
                case Unlock.HolderState.Failed: return "无法结束";
                default: return "持有中";
            }
        }

        private void DrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (var brush = new SolidBrush(Theme.Panel))
                e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, _list.Font,
                new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height),
                Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            using (var pen = new Pen(Theme.Border))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        }

        private void DrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            Color background = e.Item.Selected ? Theme.Selection : Theme.Background;
            using (var brush = new SolidBrush(background))
                e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, _list.Font,
                new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height),
                e.Item.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        private static Icon LoadIcon(string path, bool isDirectory)
        {
            var info = new NativeMethods.ShFileInfo();
            uint flags = NativeMethods.ShgfiIcon | NativeMethods.ShgfiLargeIcon;
            if (isDirectory) flags |= NativeMethods.ShgfiUseFileAttributes;
            IntPtr result = NativeMethods.SHGetFileInfo(
                path,
                isDirectory ? NativeMethods.FileAttributeDirectory : NativeMethods.FileAttributeNormal,
                ref info,
                (uint)Marshal.SizeOf(typeof(NativeMethods.ShFileInfo)),
                flags);

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return SystemIcons.Application;
            try
            {
                using (Icon temp = Icon.FromHandle(info.hIcon))
                    return (Icon)temp.Clone();
            }
            finally
            {
                NativeMethods.DestroyIcon(info.hIcon);
            }
        }

        private sealed class UiSink : IOpSink
        {
            private readonly MainForm _form;
            private volatile bool _cancelled;

            public UiSink(MainForm form)
            {
                _form = form;
            }

            public bool IsCancelled
            {
                get { return _cancelled; }
            }

            public void Cancel()
            {
                _cancelled = true;
            }

            public void Stage(string text)
            {
                _form.Post(delegate { _form._stageLabel.Text = text; });
            }

            public void Holders(IList<Holder> holders)
            {
                _form.Post(delegate { _form.SetHolders(holders); });
            }

            public void HolderState(int pid, HolderState state)
            {
                _form.Post(delegate { _form.SetHolderState(pid, state); });
            }

            public void Progress(int done, int total)
            {
                _form.Post(delegate { _form._stageLabel.Text = "进度 " + done + "/" + total; });
            }
        }
    }
}
