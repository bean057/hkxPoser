namespace hkxPoser
{
    partial class Form2
    {
        /// <summary>
        /// 必要なデザイナ変数です。
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// 使用中のリソースをすべてクリーンアップします。
        /// </summary>
        /// <param name="disposing">マネージ リソースが破棄される場合 true、破棄されない場合は false です。</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows フォーム デザイナで生成されたコード

        /// <summary>
        /// デザイナ サポートに必要なメソッドです。このメソッドの内容を
        /// コード エディタで変更しないでください。
        /// </summary>
        private void InitializeComponent()
        {
            this.components = new System.ComponentModel.Container();
            this.lbRot = new System.Windows.Forms.Label();
            this.lbTra = new System.Windows.Forms.Label();
            this.lbLocValue = new System.Windows.Forms.Label();
            this.lbRotValue = new System.Windows.Forms.Label();
            this.txtLocX = new System.Windows.Forms.TextBox();
            this.txtLocY = new System.Windows.Forms.TextBox();
            this.txtLocZ = new System.Windows.Forms.TextBox();
            this.txtRotX = new System.Windows.Forms.TextBox();
            this.txtRotY = new System.Windows.Forms.TextBox();
            this.txtRotZ = new System.Windows.Forms.TextBox();
            this.lbStep = new System.Windows.Forms.Label();
            this.cmbStep = new System.Windows.Forms.ComboBox();
            this.lbHint = new System.Windows.Forms.Label();
            this.refreshTimer = new System.Windows.Forms.Timer(this.components);
            this.toolTip1 = new System.Windows.Forms.ToolTip(this.components);
            this.btnLocZ = new hkxPoser.NotSelectableButton();
            this.btnLocY = new hkxPoser.NotSelectableButton();
            this.btnLocX = new hkxPoser.NotSelectableButton();
            this.btnRotZ = new hkxPoser.NotSelectableButton();
            this.btnRotY = new hkxPoser.NotSelectableButton();
            this.btnRotX = new hkxPoser.NotSelectableButton();
            this.SuspendLayout();
            //
            // lbRot
            //
            this.lbRot.Location = new System.Drawing.Point(62, 6);
            this.lbRot.Name = "lbRot";
            this.lbRot.Size = new System.Drawing.Size(44, 14);
            this.lbRot.Text = "Rot";
            this.lbRot.TextAlign = System.Drawing.ContentAlignment.TopCenter;
            //
            // lbTra
            //
            this.lbTra.Location = new System.Drawing.Point(10, 6);
            this.lbTra.Name = "lbTra";
            this.lbTra.Size = new System.Drawing.Size(44, 14);
            this.lbTra.Text = "Loc";
            this.lbTra.TextAlign = System.Drawing.ContentAlignment.TopCenter;
            //
            // lbLocValue
            //
            this.lbLocValue.Location = new System.Drawing.Point(118, 6);
            this.lbLocValue.Name = "lbLocValue";
            this.lbLocValue.Size = new System.Drawing.Size(66, 14);
            this.lbLocValue.Text = "Loc (unit)";
            this.lbLocValue.TextAlign = System.Drawing.ContentAlignment.TopCenter;
            //
            // lbRotValue
            //
            this.lbRotValue.Location = new System.Drawing.Point(190, 6);
            this.lbRotValue.Name = "lbRotValue";
            this.lbRotValue.Size = new System.Drawing.Size(66, 14);
            this.lbRotValue.Text = "Rot (deg)";
            this.lbRotValue.TextAlign = System.Drawing.ContentAlignment.TopCenter;
            //
            // txtLocX
            //
            this.txtLocX.Location = new System.Drawing.Point(118, 24);
            this.txtLocX.Name = "txtLocX";
            this.txtLocX.Size = new System.Drawing.Size(66, 21);
            this.txtLocX.TabIndex = 0;
            this.txtLocX.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // txtLocY
            //
            this.txtLocY.Location = new System.Drawing.Point(118, 54);
            this.txtLocY.Name = "txtLocY";
            this.txtLocY.Size = new System.Drawing.Size(66, 21);
            this.txtLocY.TabIndex = 1;
            this.txtLocY.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // txtLocZ
            //
            this.txtLocZ.Location = new System.Drawing.Point(118, 84);
            this.txtLocZ.Name = "txtLocZ";
            this.txtLocZ.Size = new System.Drawing.Size(66, 21);
            this.txtLocZ.TabIndex = 2;
            this.txtLocZ.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // txtRotX
            //
            this.txtRotX.Location = new System.Drawing.Point(190, 24);
            this.txtRotX.Name = "txtRotX";
            this.txtRotX.Size = new System.Drawing.Size(66, 21);
            this.txtRotX.TabIndex = 3;
            this.txtRotX.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // txtRotY
            //
            this.txtRotY.Location = new System.Drawing.Point(190, 54);
            this.txtRotY.Name = "txtRotY";
            this.txtRotY.Size = new System.Drawing.Size(66, 21);
            this.txtRotY.TabIndex = 4;
            this.txtRotY.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // txtRotZ
            //
            this.txtRotZ.Location = new System.Drawing.Point(190, 84);
            this.txtRotZ.Name = "txtRotZ";
            this.txtRotZ.Size = new System.Drawing.Size(66, 21);
            this.txtRotZ.TabIndex = 5;
            this.txtRotZ.TextAlign = System.Windows.Forms.HorizontalAlignment.Right;
            //
            // lbStep
            //
            this.lbStep.Location = new System.Drawing.Point(118, 116);
            this.lbStep.Name = "lbStep";
            this.lbStep.Size = new System.Drawing.Size(66, 18);
            this.lbStep.Text = "Key step";
            this.lbStep.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
            //
            // cmbStep
            //
            this.cmbStep.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbStep.Location = new System.Drawing.Point(190, 114);
            this.cmbStep.Name = "cmbStep";
            this.cmbStep.Size = new System.Drawing.Size(66, 20);
            this.cmbStep.TabIndex = 6;
            this.cmbStep.TabStop = false;
            //
            // lbHint
            //
            this.lbHint.ForeColor = System.Drawing.Color.DimGray;
            this.lbHint.Location = new System.Drawing.Point(8, 140);
            this.lbHint.Name = "lbHint";
            this.lbHint.Size = new System.Drawing.Size(256, 30);
            this.lbHint.Text = "Drag: left = bone axes, right = parent axes\r\nType a value + Enter (Esc = cancel)";
            //
            // refreshTimer
            //
            this.refreshTimer.Enabled = true;
            this.refreshTimer.Interval = 100;
            //
            // btnLocZ
            //
            this.btnLocZ.FlatAppearance.BorderColor = System.Drawing.Color.Black;
            this.btnLocZ.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnLocZ.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.btnLocZ.ForeColor = System.Drawing.Color.Blue;
            this.btnLocZ.Location = new System.Drawing.Point(10, 82);
            this.btnLocZ.Name = "btnLocZ";
            this.btnLocZ.Size = new System.Drawing.Size(44, 25);
            this.btnLocZ.Text = "Z";
            this.btnLocZ.UseVisualStyleBackColor = true;
            //
            // btnLocY
            //
            this.btnLocY.FlatAppearance.BorderColor = System.Drawing.Color.Black;
            this.btnLocY.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnLocY.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.btnLocY.ForeColor = System.Drawing.Color.Green;
            this.btnLocY.Location = new System.Drawing.Point(10, 52);
            this.btnLocY.Name = "btnLocY";
            this.btnLocY.Size = new System.Drawing.Size(44, 25);
            this.btnLocY.Text = "Y";
            this.btnLocY.UseVisualStyleBackColor = true;
            //
            // btnLocX
            //
            this.btnLocX.FlatAppearance.BorderColor = System.Drawing.Color.Black;
            this.btnLocX.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnLocX.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.btnLocX.ForeColor = System.Drawing.Color.Red;
            this.btnLocX.Location = new System.Drawing.Point(10, 22);
            this.btnLocX.Name = "btnLocX";
            this.btnLocX.Size = new System.Drawing.Size(44, 25);
            this.btnLocX.Text = "X";
            this.btnLocX.UseVisualStyleBackColor = true;
            //
            // btnRotZ
            //
            this.btnRotZ.FlatAppearance.BorderColor = System.Drawing.Color.Black;
            this.btnRotZ.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnRotZ.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.btnRotZ.ForeColor = System.Drawing.Color.Blue;
            this.btnRotZ.Location = new System.Drawing.Point(62, 82);
            this.btnRotZ.Name = "btnRotZ";
            this.btnRotZ.Size = new System.Drawing.Size(44, 25);
            this.btnRotZ.Text = "Z";
            this.btnRotZ.UseVisualStyleBackColor = true;
            //
            // btnRotY
            //
            this.btnRotY.FlatAppearance.BorderColor = System.Drawing.Color.Black;
            this.btnRotY.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnRotY.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.btnRotY.ForeColor = System.Drawing.Color.Green;
            this.btnRotY.Location = new System.Drawing.Point(62, 52);
            this.btnRotY.Name = "btnRotY";
            this.btnRotY.Size = new System.Drawing.Size(44, 25);
            this.btnRotY.Text = "Y";
            this.btnRotY.UseVisualStyleBackColor = true;
            //
            // btnRotX
            //
            this.btnRotX.FlatAppearance.BorderColor = System.Drawing.Color.Black;
            this.btnRotX.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnRotX.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            this.btnRotX.ForeColor = System.Drawing.Color.Red;
            this.btnRotX.Location = new System.Drawing.Point(62, 22);
            this.btnRotX.Name = "btnRotX";
            this.btnRotX.Size = new System.Drawing.Size(44, 25);
            this.btnRotX.Text = "X";
            this.btnRotX.UseVisualStyleBackColor = true;
            //
            // Form2
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(266, 174);
            this.Controls.Add(this.lbHint);
            this.Controls.Add(this.cmbStep);
            this.Controls.Add(this.lbStep);
            this.Controls.Add(this.txtRotZ);
            this.Controls.Add(this.txtRotY);
            this.Controls.Add(this.txtRotX);
            this.Controls.Add(this.txtLocZ);
            this.Controls.Add(this.txtLocY);
            this.Controls.Add(this.txtLocX);
            this.Controls.Add(this.lbRotValue);
            this.Controls.Add(this.lbLocValue);
            this.Controls.Add(this.btnLocZ);
            this.Controls.Add(this.btnLocY);
            this.Controls.Add(this.btnLocX);
            this.Controls.Add(this.lbTra);
            this.Controls.Add(this.btnRotZ);
            this.Controls.Add(this.btnRotY);
            this.Controls.Add(this.btnRotX);
            this.Controls.Add(this.lbRot);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedToolWindow;
            this.Name = "Form2";
            this.Text = "Transform";
            this.TopMost = true;
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Label lbRot;
        private NotSelectableButton btnRotX;
        private NotSelectableButton btnRotY;
        private NotSelectableButton btnRotZ;
        private NotSelectableButton btnLocZ;
        private NotSelectableButton btnLocY;
        private NotSelectableButton btnLocX;
        private System.Windows.Forms.Label lbTra;
        private System.Windows.Forms.Label lbLocValue;
        private System.Windows.Forms.Label lbRotValue;
        private System.Windows.Forms.TextBox txtLocX;
        private System.Windows.Forms.TextBox txtLocY;
        private System.Windows.Forms.TextBox txtLocZ;
        private System.Windows.Forms.TextBox txtRotX;
        private System.Windows.Forms.TextBox txtRotY;
        private System.Windows.Forms.TextBox txtRotZ;
        private System.Windows.Forms.Label lbStep;
        private System.Windows.Forms.ComboBox cmbStep;
        private System.Windows.Forms.Label lbHint;
        private System.Windows.Forms.Timer refreshTimer;
        private System.Windows.Forms.ToolTip toolTip1;
    }
}
