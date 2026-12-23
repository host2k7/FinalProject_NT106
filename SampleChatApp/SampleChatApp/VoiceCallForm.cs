using System;
using System.Drawing;
using System.Windows.Forms;

namespace SampleChatApp
{
    public sealed class VoiceCallForm : Form
    {
        private readonly VoiceCallController _controller;
        private readonly Label _lblPeer = new();
        private readonly Label _lblStatus = new();
        private readonly Button _btnAccept = new();
        private readonly Button _btnMute = new();
        private readonly Button _btnSpeaker = new();
        private readonly Button _btnHangup = new();
        private readonly System.Windows.Forms.Timer _durationTimer = new() { Interval = 1000 };
        private bool _allowClose;
        private bool _isClosing;

        public VoiceCallForm(VoiceCallController controller)
        {
            _controller = controller;

            Text = "Cuộc gọi thoại";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            Size = new Size(340, 210);
            BackColor = Color.FromArgb(30, 32, 38);

            _lblPeer.SetBounds(16, 20, 292, 32);
            _lblPeer.ForeColor = Color.White;
            _lblPeer.Font = new Font("Segoe UI", 13F, FontStyle.Bold);
            _lblPeer.TextAlign = ContentAlignment.MiddleCenter;

            _lblStatus.SetBounds(16, 56, 292, 24);
            _lblStatus.ForeColor = Color.LightGray;
            _lblStatus.Font = new Font("Segoe UI", 9.5F);
            _lblStatus.TextAlign = ContentAlignment.MiddleCenter;

            StyleButton(_btnAccept, "Trả lời", Color.FromArgb(46, 160, 67));
            StyleButton(_btnMute, "Tắt mic", Color.FromArgb(68, 72, 82));
            StyleButton(_btnSpeaker, "Tắt loa", Color.FromArgb(68, 72, 82));
            StyleButton(_btnHangup, "Kết thúc", Color.FromArgb(218, 54, 51));

            _btnAccept.Click += (_, _) => _controller.AcceptCall();
            _btnMute.Click += (_, _) => _controller.ToggleMic();
            _btnSpeaker.Click += (_, _) => _controller.ToggleSpeaker();
            _btnHangup.Click += (_, _) => _controller.EndOrReject();

            Controls.AddRange(new Control[] { _lblPeer, _lblStatus, _btnAccept, _btnMute, _btnSpeaker, _btnHangup });

            _durationTimer.Tick += (_, _) => UpdateDurationText();
            FormClosing += OnFormClosing;
        }

        public void SyncUi()
        {
            _lblPeer.Text = _controller.PeerDisplayName;
            _btnAccept.Visible = false;
            _btnMute.Visible = false;
            _btnSpeaker.Visible = false;
            _btnHangup.Visible = true;

            switch (_controller.State)
            {
                case VoiceCallState.Outgoing:
                    _durationTimer.Stop();
                    _lblStatus.Text = "Đang gọi...";
                    _btnHangup.Text = "Hủy";
                    _btnHangup.SetBounds(105, 112, 114, 38);
                    break;

                case VoiceCallState.Incoming:
                    _durationTimer.Stop();
                    _lblStatus.Text = _controller.IsAccepting ? "Đang kết nối..." : "Cuộc gọi đến...";
                    _btnAccept.Visible = true;
                    _btnAccept.Enabled = !_controller.IsAccepting;
                    _btnAccept.SetBounds(48, 112, 106, 38);
                    _btnHangup.Text = "Từ chối";
                    _btnHangup.SetBounds(170, 112, 106, 38);
                    break;

                case VoiceCallState.InCall:
                    _btnMute.Visible = true;
                    _btnSpeaker.Visible = true;
                    _btnMute.Text = _controller.IsMicMuted ? "Bật mic" : "Tắt mic";
                    _btnSpeaker.Text = _controller.IsSpeakerMuted ? "Bật loa" : "Tắt loa";
                    _btnMute.SetBounds(20, 112, 90, 38);
                    _btnSpeaker.SetBounds(118, 112, 90, 38);
                    _btnHangup.Text = "Kết thúc";
                    _btnHangup.SetBounds(216, 112, 90, 38);
                    UpdateDurationText();
                    _durationTimer.Start();
                    break;
            }
        }

        public void CloseFromController()
        {
            _allowClose = true;
            _durationTimer.Stop();
            if (!_isClosing && !IsDisposed)
                Close();
        }

        private void UpdateDurationText()
        {
            if (_controller.ConnectedAtUtc is not DateTime started) return;
            TimeSpan elapsed = DateTime.UtcNow - started;
            _lblStatus.Text = $"Đang gọi  {elapsed:mm\\:ss}";
        }

        private void OnFormClosing(object? sender, FormClosingEventArgs e)
        {
            _isClosing = true;
            _durationTimer.Stop();
            if (!_allowClose && _controller.State != VoiceCallState.Idle)
                _controller.EndOrReject();
        }

        private static void StyleButton(Button btn, string text, Color color)
        {
            btn.Text = text;
            btn.BackColor = color;
            btn.ForeColor = Color.White;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 0;
            btn.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            btn.Cursor = Cursors.Hand;
        }
    }
}