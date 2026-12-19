namespace SampleChatApp
{
    partial class friendrequests
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;
        private Label titleLabel;
        private FlowLayoutPanel requestsFlow;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            titleLabel = new Label();
            requestsFlow = new FlowLayoutPanel();
            loimoi_btn = new Button();
            SuspendLayout();
            // 
            // titleLabel
            // 
            titleLabel.Dock = DockStyle.Top;
            titleLabel.Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold);
            titleLabel.ForeColor = Color.White;
            titleLabel.Location = new Point(0, 0);
            titleLabel.Name = "titleLabel";
            titleLabel.Padding = new Padding(12, 0, 0, 0);
            titleLabel.Size = new Size(421, 48);
            titleLabel.TabIndex = 1;
            titleLabel.Text = "Lời mời kết bạn";
            titleLabel.TextAlign = ContentAlignment.MiddleLeft;
            // 
            // requestsFlow
            // 
            requestsFlow.AutoScroll = true;
            requestsFlow.BackColor = Color.FromArgb(35, 36, 40);
            requestsFlow.Dock = DockStyle.Fill;
            requestsFlow.FlowDirection = FlowDirection.TopDown;
            requestsFlow.Location = new Point(0, 48);
            requestsFlow.Margin = new Padding(0);
            requestsFlow.Name = "requestsFlow";
            requestsFlow.Padding = new Padding(8);
            requestsFlow.Size = new Size(421, 418);
            requestsFlow.TabIndex = 0;
            requestsFlow.WrapContents = false;
            // 
            // loimoi_btn
            // 
            loimoi_btn.Location = new Point(266, 12);
            loimoi_btn.Name = "loimoi_btn";
            loimoi_btn.Size = new Size(134, 25);
            loimoi_btn.TabIndex = 2;
            loimoi_btn.Text = "Tạo lời mời";
            loimoi_btn.UseVisualStyleBackColor = true;
            loimoi_btn.Click += loimoi_btn_Click;
            // 
            // friendrequests
            // 
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = AutoScaleMode.Font;
            BackColor = Color.FromArgb(35, 36, 40);
            ClientSize = new Size(421, 466);
            Controls.Add(loimoi_btn);
            Controls.Add(requestsFlow);
            Controls.Add(titleLabel);
            MinimumSize = new Size(380, 320);
            Name = "friendrequests";
            Text = "Friend Requests";
            Load += friendrequests_Load;
            ResumeLayout(false);
        }

        #endregion

        private Button loimoi_btn;
    }
}
