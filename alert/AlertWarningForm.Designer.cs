
namespace VisionControlNet
{
    partial class AlertWarningForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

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
            this.uiTableLayoutPanel1 = new Sunny.UI.UITableLayoutPanel();
            this.StartTimeText = new Sunny.UI.UITextBox();
            this.ErrorMsgText = new Sunny.UI.UITextBox();
            this.ErrorCodeText = new Sunny.UI.UITextBox();
            this.uiLabel2 = new Sunny.UI.UILabel();
            this.uiLabel3 = new Sunny.UI.UILabel();
            this.uiLabel4 = new Sunny.UI.UILabel();
            this.uiLabel1 = new Sunny.UI.UILabel();
            this.ErrorDetailText = new Sunny.UI.UITextBox();
            this.uiTableLayoutPanel2 = new Sunny.UI.UITableLayoutPanel();
            this.ListErrorData = new Sunny.UI.UIListBox();
            this.MakeSureBtn = new Sunny.UI.UIButton();
            this.uiTableLayoutPanel1.SuspendLayout();
            this.uiTableLayoutPanel2.SuspendLayout();
            this.SuspendLayout();
            // 
            // uiTableLayoutPanel1
            // 
            this.uiTableLayoutPanel1.ColumnCount = 2;
            this.uiTableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 37.02703F));
            this.uiTableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 62.97297F));
            this.uiTableLayoutPanel1.Controls.Add(this.StartTimeText, 1, 3);
            this.uiTableLayoutPanel1.Controls.Add(this.ErrorMsgText, 1, 2);
            this.uiTableLayoutPanel1.Controls.Add(this.ErrorCodeText, 1, 1);
            this.uiTableLayoutPanel1.Controls.Add(this.uiLabel2, 0, 1);
            this.uiTableLayoutPanel1.Controls.Add(this.uiLabel3, 0, 2);
            this.uiTableLayoutPanel1.Controls.Add(this.uiLabel4, 0, 3);
            this.uiTableLayoutPanel1.Controls.Add(this.uiLabel1, 0, 0);
            this.uiTableLayoutPanel1.Controls.Add(this.ErrorDetailText, 1, 0);
            this.uiTableLayoutPanel1.Dock = System.Windows.Forms.DockStyle.Top;
            this.uiTableLayoutPanel1.Location = new System.Drawing.Point(0, 35);
            this.uiTableLayoutPanel1.Name = "uiTableLayoutPanel1";
            this.uiTableLayoutPanel1.RowCount = 4;
            this.uiTableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 23.07692F));
            this.uiTableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 23.07692F));
            this.uiTableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 23.07692F));
            this.uiTableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 30.76923F));
            this.uiTableLayoutPanel1.Size = new System.Drawing.Size(370, 146);
            this.uiTableLayoutPanel1.TabIndex = 0;
            this.uiTableLayoutPanel1.TagString = null;
            // 
            // StartTimeText
            // 
            this.StartTimeText.Cursor = System.Windows.Forms.Cursors.IBeam;
            this.StartTimeText.Dock = System.Windows.Forms.DockStyle.Fill;
            this.StartTimeText.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.StartTimeText.Location = new System.Drawing.Point(141, 104);
            this.StartTimeText.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.StartTimeText.MinimumSize = new System.Drawing.Size(1, 16);
            this.StartTimeText.Name = "StartTimeText";
            this.StartTimeText.Padding = new System.Windows.Forms.Padding(5);
            this.StartTimeText.ShowText = false;
            this.StartTimeText.Size = new System.Drawing.Size(225, 37);
            this.StartTimeText.TabIndex = 5;
            this.StartTimeText.TextAlignment = System.Drawing.ContentAlignment.MiddleLeft;
            this.StartTimeText.Watermark = "";
            // 
            // ErrorMsgText
            // 
            this.ErrorMsgText.Cursor = System.Windows.Forms.Cursors.IBeam;
            this.ErrorMsgText.Dock = System.Windows.Forms.DockStyle.Fill;
            this.ErrorMsgText.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.ErrorMsgText.Location = new System.Drawing.Point(141, 71);
            this.ErrorMsgText.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.ErrorMsgText.MinimumSize = new System.Drawing.Size(1, 16);
            this.ErrorMsgText.Name = "ErrorMsgText";
            this.ErrorMsgText.Padding = new System.Windows.Forms.Padding(5);
            this.ErrorMsgText.ShowText = false;
            this.ErrorMsgText.Size = new System.Drawing.Size(225, 23);
            this.ErrorMsgText.TabIndex = 5;
            this.ErrorMsgText.TextAlignment = System.Drawing.ContentAlignment.MiddleLeft;
            this.ErrorMsgText.Watermark = "";
            // 
            // ErrorCodeText
            // 
            this.ErrorCodeText.Cursor = System.Windows.Forms.Cursors.IBeam;
            this.ErrorCodeText.Dock = System.Windows.Forms.DockStyle.Fill;
            this.ErrorCodeText.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.ErrorCodeText.Location = new System.Drawing.Point(141, 38);
            this.ErrorCodeText.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.ErrorCodeText.MinimumSize = new System.Drawing.Size(1, 16);
            this.ErrorCodeText.Name = "ErrorCodeText";
            this.ErrorCodeText.Padding = new System.Windows.Forms.Padding(5);
            this.ErrorCodeText.ShowText = false;
            this.ErrorCodeText.Size = new System.Drawing.Size(225, 23);
            this.ErrorCodeText.TabIndex = 5;
            this.ErrorCodeText.TextAlignment = System.Drawing.ContentAlignment.MiddleLeft;
            this.ErrorCodeText.Watermark = "";
            // 
            // uiLabel2
            // 
            this.uiLabel2.Anchor = System.Windows.Forms.AnchorStyles.None;
            this.uiLabel2.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.uiLabel2.ForeColor = System.Drawing.Color.White;
            this.uiLabel2.Location = new System.Drawing.Point(3, 38);
            this.uiLabel2.Name = "uiLabel2";
            this.uiLabel2.Size = new System.Drawing.Size(131, 23);
            this.uiLabel2.TabIndex = 1;
            this.uiLabel2.Text = "Error Code";
            this.uiLabel2.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // uiLabel3
            // 
            this.uiLabel3.Anchor = System.Windows.Forms.AnchorStyles.None;
            this.uiLabel3.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.uiLabel3.ForeColor = System.Drawing.Color.White;
            this.uiLabel3.Location = new System.Drawing.Point(3, 71);
            this.uiLabel3.Name = "uiLabel3";
            this.uiLabel3.Size = new System.Drawing.Size(131, 23);
            this.uiLabel3.TabIndex = 2;
            this.uiLabel3.Text = "Error Msg";
            this.uiLabel3.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // uiLabel4
            // 
            this.uiLabel4.Anchor = System.Windows.Forms.AnchorStyles.None;
            this.uiLabel4.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.uiLabel4.ForeColor = System.Drawing.Color.White;
            this.uiLabel4.Location = new System.Drawing.Point(3, 111);
            this.uiLabel4.Name = "uiLabel4";
            this.uiLabel4.Size = new System.Drawing.Size(131, 23);
            this.uiLabel4.TabIndex = 3;
            this.uiLabel4.Text = "Start Time";
            this.uiLabel4.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // uiLabel1
            // 
            this.uiLabel1.Anchor = System.Windows.Forms.AnchorStyles.None;
            this.uiLabel1.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.uiLabel1.ForeColor = System.Drawing.Color.White;
            this.uiLabel1.Location = new System.Drawing.Point(3, 5);
            this.uiLabel1.Name = "uiLabel1";
            this.uiLabel1.Size = new System.Drawing.Size(131, 23);
            this.uiLabel1.TabIndex = 0;
            this.uiLabel1.Text = "Error Detail";
            this.uiLabel1.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // ErrorDetailText
            // 
            this.ErrorDetailText.Cursor = System.Windows.Forms.Cursors.IBeam;
            this.ErrorDetailText.Dock = System.Windows.Forms.DockStyle.Fill;
            this.ErrorDetailText.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.ErrorDetailText.Location = new System.Drawing.Point(141, 5);
            this.ErrorDetailText.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.ErrorDetailText.MinimumSize = new System.Drawing.Size(1, 16);
            this.ErrorDetailText.Name = "ErrorDetailText";
            this.ErrorDetailText.Padding = new System.Windows.Forms.Padding(5);
            this.ErrorDetailText.ShowText = false;
            this.ErrorDetailText.Size = new System.Drawing.Size(225, 23);
            this.ErrorDetailText.TabIndex = 4;
            this.ErrorDetailText.TextAlignment = System.Drawing.ContentAlignment.MiddleLeft;
            this.ErrorDetailText.Watermark = "";
            // 
            // uiTableLayoutPanel2
            // 
            this.uiTableLayoutPanel2.ColumnCount = 1;
            this.uiTableLayoutPanel2.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50F));
            this.uiTableLayoutPanel2.Controls.Add(this.ListErrorData, 0, 0);
            this.uiTableLayoutPanel2.Controls.Add(this.MakeSureBtn, 0, 1);
            this.uiTableLayoutPanel2.Dock = System.Windows.Forms.DockStyle.Bottom;
            this.uiTableLayoutPanel2.Location = new System.Drawing.Point(0, 181);
            this.uiTableLayoutPanel2.Name = "uiTableLayoutPanel2";
            this.uiTableLayoutPanel2.RowCount = 2;
            this.uiTableLayoutPanel2.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 74.31193F));
            this.uiTableLayoutPanel2.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25.68807F));
            this.uiTableLayoutPanel2.Size = new System.Drawing.Size(370, 150);
            this.uiTableLayoutPanel2.TabIndex = 1;
            this.uiTableLayoutPanel2.TagString = null;
            // 
            // ListErrorData
            // 
            this.ListErrorData.Dock = System.Windows.Forms.DockStyle.Fill;
            this.ListErrorData.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.ListErrorData.HoverColor = System.Drawing.Color.FromArgb(((int)(((byte)(155)))), ((int)(((byte)(200)))), ((int)(((byte)(255)))));
            this.ListErrorData.ItemSelectForeColor = System.Drawing.Color.White;
            this.ListErrorData.Location = new System.Drawing.Point(4, 5);
            this.ListErrorData.Margin = new System.Windows.Forms.Padding(4, 5, 4, 5);
            this.ListErrorData.MinimumSize = new System.Drawing.Size(1, 1);
            this.ListErrorData.Name = "ListErrorData";
            this.ListErrorData.Padding = new System.Windows.Forms.Padding(2);
            this.ListErrorData.ShowText = false;
            this.ListErrorData.Size = new System.Drawing.Size(362, 101);
            this.ListErrorData.TabIndex = 0;
            this.ListErrorData.Text = null;
            this.ListErrorData.SelectedIndexChanged += new System.EventHandler(this.ListErrorData_SelectedIndexChanged);
            // 
            // MakeSureBtn
            // 
            this.MakeSureBtn.Cursor = System.Windows.Forms.Cursors.Hand;
            this.MakeSureBtn.Dock = System.Windows.Forms.DockStyle.Right;
            this.MakeSureBtn.FillColor = System.Drawing.Color.FromArgb(((int)(((byte)(242)))), ((int)(((byte)(242)))), ((int)(((byte)(244)))));
            this.MakeSureBtn.Font = new System.Drawing.Font("宋体", 12F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.MakeSureBtn.ForeColor = System.Drawing.Color.Black;
            this.MakeSureBtn.Location = new System.Drawing.Point(212, 114);
            this.MakeSureBtn.MinimumSize = new System.Drawing.Size(1, 1);
            this.MakeSureBtn.Name = "MakeSureBtn";
            this.MakeSureBtn.RectColor = System.Drawing.Color.FromArgb(((int)(((byte)(242)))), ((int)(((byte)(242)))), ((int)(((byte)(244)))));
            this.MakeSureBtn.Size = new System.Drawing.Size(155, 33);
            this.MakeSureBtn.TabIndex = 1;
            this.MakeSureBtn.Text = "Make Sure";
            this.MakeSureBtn.TipsFont = new System.Drawing.Font("宋体", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.MakeSureBtn.Click += new System.EventHandler(this.MakeSureBtn_Click);
            // 
            // AlertWarningForm
            // 
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            this.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(235)))), ((int)(((byte)(115)))), ((int)(((byte)(115)))));
            this.ClientSize = new System.Drawing.Size(370, 331);
            this.ControlBox = false;
            this.Controls.Add(this.uiTableLayoutPanel2);
            this.Controls.Add(this.uiTableLayoutPanel1);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "AlertWarningForm";
            this.RectColor = System.Drawing.Color.Black;
            this.ShowIcon = false;
            this.ShowInTaskbar = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Alert";
            this.TextAlignment = System.Drawing.StringAlignment.Center;
            this.TitleColor = System.Drawing.Color.FromArgb(((int)(((byte)(235)))), ((int)(((byte)(115)))), ((int)(((byte)(115)))));
            this.TopMost = true;
            this.ZoomScaleRect = new System.Drawing.Rectangle(15, 15, 800, 450);
            this.Load += new System.EventHandler(this.AlertWarningForm_Load);
            this.uiTableLayoutPanel1.ResumeLayout(false);
            this.uiTableLayoutPanel2.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        private Sunny.UI.UITableLayoutPanel uiTableLayoutPanel1;
        private Sunny.UI.UITableLayoutPanel uiTableLayoutPanel2;
        private Sunny.UI.UIListBox ListErrorData;
        private Sunny.UI.UIButton MakeSureBtn;
        private Sunny.UI.UILabel uiLabel1;
        private Sunny.UI.UILabel uiLabel2;
        private Sunny.UI.UILabel uiLabel3;
        private Sunny.UI.UILabel uiLabel4;
        private Sunny.UI.UITextBox StartTimeText;
        private Sunny.UI.UITextBox ErrorMsgText;
        private Sunny.UI.UITextBox ErrorCodeText;
        private Sunny.UI.UITextBox ErrorDetailText;
    }
}