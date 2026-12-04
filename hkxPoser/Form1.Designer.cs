namespace hkxPoser
{
    partial class Form1
    {
        /// <summary>
        /// 必要なデザイナー変数です。
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// 使用中のリソースをすべてクリーンアップします。
        /// </summary>
        /// <param name="disposing">マネージ リソースを破棄する場合は true を指定し、その他の場合は false を指定します。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                viewer.Dispose();

            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows フォーム デザイナーで生成されたコード

        /// <summary>
        /// デザイナー サポートに必要なメソッドです。このメソッドの内容を
        /// コード エディターで変更しないでください。
        /// </summary>
        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.timer1 = new System.Windows.Forms.Timer(this.components);
            this.menuStrip1 = new System.Windows.Forms.MenuStrip();
            this.timeline = new hkxPoser.TimelineControl();
            this.statusStrip1 = new System.Windows.Forms.StatusStrip();
            this.statusFrame = new System.Windows.Forms.ToolStripStatusLabel();
            this.statusRange = new System.Windows.Forms.ToolStripStatusLabel();
            this.statusBone = new System.Windows.Forms.ToolStripStatusLabel();
            this.statusStep = new System.Windows.Forms.ToolStripStatusLabel();
            this.statusInfo = new System.Windows.Forms.ToolStripStatusLabel();
            this.statusStrip1.SuspendLayout();
            this.SuspendLayout();
            //
            // timer1
            //
            this.timer1.Interval = 15;
            this.timer1.Tick += new System.EventHandler(this.timer1_Tick);
            //
            // menuStrip1
            //
            this.menuStrip1.Location = new System.Drawing.Point(0, 0);
            this.menuStrip1.Name = "menuStrip1";
            this.menuStrip1.Size = new System.Drawing.Size(640, 24);
            this.menuStrip1.TabIndex = 0;
            this.menuStrip1.Text = "menuStrip1";
            //
            // timeline
            //
            this.timeline.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.timeline.Location = new System.Drawing.Point(0, 216);
            this.timeline.Name = "timeline";
            this.timeline.Size = new System.Drawing.Size(640, 38);
            this.timeline.TabIndex = 1;
            this.timeline.ValueChanged += new System.EventHandler(this.timeline_ValueChanged);
            this.timeline.MouseDown += new System.Windows.Forms.MouseEventHandler(this.timeline_MouseDown);
            //
            // statusStrip1
            //
            this.statusStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            this.statusFrame,
            this.statusRange,
            this.statusBone,
            this.statusStep,
            this.statusInfo});
            this.statusStrip1.Location = new System.Drawing.Point(0, 254);
            this.statusStrip1.Name = "statusStrip1";
            this.statusStrip1.ShowItemToolTips = true;
            this.statusStrip1.Size = new System.Drawing.Size(640, 22);
            this.statusStrip1.TabIndex = 2;
            //
            // statusFrame
            //
            this.statusFrame.Name = "statusFrame";
            this.statusFrame.Text = "Frame";
            this.statusFrame.ToolTipText = "Current frame / last frame, time";
            //
            // statusRange
            //
            this.statusRange.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            this.statusRange.Name = "statusRange";
            this.statusRange.Text = "In";
            this.statusRange.ToolTipText = "Edit range: Mark In .. current frame (Clip menu)";
            //
            // statusBone
            //
            this.statusBone.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            this.statusBone.Name = "statusBone";
            this.statusBone.Text = "Bone";
            this.statusBone.ToolTipText = "Selected bone";
            //
            // statusStep
            //
            this.statusStep.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            this.statusStep.Name = "statusStep";
            this.statusStep.Text = "Step";
            this.statusStep.ToolTipText = "Keyboard rotation step ( [ / ] to change, Shift = fine )";
            //
            // statusInfo
            //
            this.statusInfo.BorderSides = System.Windows.Forms.ToolStripStatusLabelBorderSides.Left;
            this.statusInfo.Name = "statusInfo";
            this.statusInfo.Spring = true;
            this.statusInfo.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            //
            // Form1
            //
            this.AllowDrop = true;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(640, 276);
            this.Controls.Add(this.timeline);
            this.Controls.Add(this.statusStrip1);
            this.Controls.Add(this.menuStrip1);
            this.KeyPreview = true;
            this.MainMenuStrip = this.menuStrip1;
            this.Name = "Form1";
            this.Text = "hkxPoser";
            this.DragDrop += new System.Windows.Forms.DragEventHandler(this.Form1_DragDrop);
            this.DragOver += new System.Windows.Forms.DragEventHandler(this.Form1_DragOver);
            this.KeyUp += new System.Windows.Forms.KeyEventHandler(this.Form1_KeyUp);
            this.MouseDown += new System.Windows.Forms.MouseEventHandler(this.Form1_MouseDown);
            this.statusStrip1.ResumeLayout(false);
            this.statusStrip1.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion
        private System.Windows.Forms.Timer timer1;
        private System.Windows.Forms.MenuStrip menuStrip1;
        private TimelineControl timeline;
        private System.Windows.Forms.StatusStrip statusStrip1;
        private System.Windows.Forms.ToolStripStatusLabel statusFrame;
        private System.Windows.Forms.ToolStripStatusLabel statusRange;
        private System.Windows.Forms.ToolStripStatusLabel statusBone;
        private System.Windows.Forms.ToolStripStatusLabel statusStep;
        private System.Windows.Forms.ToolStripStatusLabel statusInfo;
    }
}
