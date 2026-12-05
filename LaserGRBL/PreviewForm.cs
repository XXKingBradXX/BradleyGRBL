//Copyright (c) 2016-2021 Diego Settimi - https://github.com/arkypita/

// This program is free software; you can redistribute it and/or modify  it under the terms of the GPLv3 General Public License as published by  the Free Software Foundation; either version 3 of the License, or (at  your option) any later version.
// This program is distributed in the hope that it will be useful, but  WITHOUT ANY WARRANTY; without even the implied warranty of  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GPLv3  General Public License for more details.
// You should have received a copy of the GPLv3 General Public License  along with this program; if not, write to the Free Software  Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA 02111-1307,  USA. using System;

using LaserGRBL.Icons;
using LaserGRBL.UserControls;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace LaserGRBL
{
    /// <summary>
    /// Description of PreviewForm.
    /// </summary>
    public partial class PreviewForm : System.Windows.Forms.UserControl
	{
		private GrblCore mCore;
		public IGrblPanel GrblPanel { private set; get; } = null;

		public PreviewForm()
		{
			InitializeComponent();
            CreatePanel();
            CustomButtonArea.OrderChanged += CustomButtonArea_OrderChanged;
			IconsMgr.PrepareButton(BtnReset, "custom-reset");
            IconsMgr.PrepareButton(BtnUnlock, "custom-unlock");
            IconsMgr.PrepareButton(BtnHoming, "custom-homing");
            IconsMgr.PrepareButton(BtnZeroing, "custom-zeroing");
            IconsMgr.PrepareButton(BtnResume, "custom-resume");
            IconsMgr.PrepareButton(BtnStop, "custom-stop");
            if (IconsMgr.LegacyIcons)
            {
                BtnReset.BorderStyle = BorderStyle.FixedSingle;
                BtnUnlock.BorderStyle = BorderStyle.FixedSingle;
                BtnHoming.BorderStyle = BorderStyle.FixedSingle;
                BtnZeroing.BorderStyle = BorderStyle.FixedSingle;
                BtnResume.BorderStyle = BorderStyle.FixedSingle;
                BtnStop.BorderStyle = BorderStyle.FixedSingle;
            }
            else
            {
                BtnReset.BorderStyle = BorderStyle.None;
                BtnUnlock.BorderStyle = BorderStyle.None;
                BtnHoming.BorderStyle = BorderStyle.None;
                BtnZeroing.BorderStyle = BorderStyle.None;
                BtnResume.BorderStyle = BorderStyle.None;
                BtnStop.BorderStyle = BorderStyle.None;
                BtnReset.RoundedBorders = true;
                BtnUnlock.RoundedBorders = true;
                BtnHoming.RoundedBorders = true;
                BtnZeroing.RoundedBorders = true;
                BtnResume.RoundedBorders = true;
                BtnStop.RoundedBorders = true;
            }
        }

        private OutlineShortcutButton outlineShortcut, alignShortcut;

        internal void AttachCameraAlign(EventHandler run, EventHandler setAddress)
        {
            alignShortcut = new OutlineShortcutButton("Align", 14f);
            alignShortcut.Name = "BtnCameraAlign";
            alignShortcut.AccessibleName = "Align job to the net";
            alignShortcut.AccessibleRole = AccessibleRole.PushButton;
            alignShortcut.MouseClick += (sender, e) =>
            {
                if (e.Button == MouseButtons.Left && !CustomButtonArea.ButtonPositionUnlocked)
                    run(sender, e);
            };
            ContextMenuStrip menu = new ContextMenuStrip(components);
            menu.Items.Add("Set Camera Page…", null, setAddress);
            alignShortcut.ContextMenuStrip = menu;
            TT.SetToolTip(alignShortcut, "Align: camera finds the net, job moves onto the logo spot (machine doesn't move) • Right-click to set the camera page");
            CustomButtonArea.Controls.Add(alignShortcut);
        }

        internal void AttachOutlineShortcut(EventHandler run, EventHandler adjustSpeed)
        {
            outlineShortcut = new OutlineShortcutButton("3%", 21f);
            outlineShortcut.Name = "BtnOutlineOnce";
            outlineShortcut.AccessibleName = "Outline at 3%";
            outlineShortcut.AccessibleRole = AccessibleRole.PushButton;
            // Match the custom buttons' unavailable styling without disabling the speed menu.
            // Left-click still goes through the original preflight and confirmation.
            outlineShortcut.MouseClick += (sender, e) =>
            {
                if (e.Button == MouseButtons.Left && !CustomButtonArea.ButtonPositionUnlocked)
                    run(sender, e);
            };
            ContextMenuStrip menu = new ContextMenuStrip(components);
            menu.Items.Add("Adjust Speed…", null, adjustSpeed);
            outlineShortcut.ContextMenuStrip = menu;
            TT.SetToolTip(outlineShortcut, "Outline at 3% • Single pass • Right-click to adjust speed");
            CustomButtonArea.Controls.Add(outlineShortcut);
        }

        private sealed class OutlineShortcutButton : ImageButton
        {
            private bool unavailable = true;
            private readonly string glyphText;
            private readonly float glyphSize;

            internal OutlineShortcutButton(string text, float size)
            {
                glyphText = text;
                glyphSize = size;
                SizingMode = SizingModes.StretchImage;
                RoundedBorders = true;
                BorderStyle = IconsMgr.LegacyIcons ? BorderStyle.FixedSingle : BorderStyle.None;
                Size = new Size(49, 49);
                Margin = new Padding(2);
                UpdateGlyph();
            }

            internal void UpdateGlyph()
            {
                Image previous = Image;
                Bitmap glyph = new Bitmap(48, 48);
                using (Graphics graphics = Graphics.FromImage(glyph))
                using (Font font = new Font(FontFamily.GenericSansSerif, glyphSize, FontStyle.Bold, GraphicsUnit.Pixel))
                using (Brush brush = new SolidBrush(ColorScheme.FormForeColor))
                using (StringFormat format = new StringFormat())
                {
                    graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    format.Alignment = StringAlignment.Center;
                    format.LineAlignment = StringAlignment.Center;
                    graphics.DrawString(glyphText, font, brush, new RectangleF(0, 0, 48, 48), format);
                }
                Image = glyph;
                previous?.Dispose();
            }

            internal void RefreshAvailability(bool available)
            {
                if (unavailable == !available)
                    return;
                unavailable = !available;
                Invalidate();
            }

            protected override bool DrawDisabled() => unavailable || base.DrawDisabled();

            protected override void Dispose(bool disposing)
            {
                if (disposing && Image != null)
                {
                    Image image = Image;
                    Image = null;
                    image.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        private void CreatePanel()
        {
			if (GrblPanel != null)
            {
                tableLayoutPanel1.Controls.Remove(GrblPanel as Control);
				(GrblPanel as Control).Dispose();
            }
            if (Settings.RequestedGraphicMode == Settings.GraphicMode.GDI)
                GrblPanel = new GrblPanel();
            else
                GrblPanel = new GrblPanel3D();

			if (mCore != null) GrblPanel.SetCore(mCore);
            (GrblPanel as Control).Dock = DockStyle.Fill;
            tableLayoutPanel1.Controls.Add(GrblPanel as Control);
        }

        private void CustomButtonArea_OrderChanged(int oldindex, int newindex)
		{
			CustomButtons.Reorder(oldindex, newindex);
			RefreshCustomButtons();
		}

		public void SetCore(GrblCore core)
		{
			mCore = core;
            GrblPanel.SetCore(core);

            BtnUnlock.Visible = mCore.Type == Firmware.Grbl;

            RefreshCustomButtons();
			TimerUpdate();
		}

		public void TimerUpdate()
		{
            GrblPanel.TimerUpdate();
			SuspendLayout();
			BtnReset.Enabled = mCore.CanResetGrbl;
			BtnHoming.Visible = GrblCore.Configuration.HomingEnabled;
			BtnHoming.Enabled = mCore.CanDoHoming;
			BtnUnlock.Enabled = mCore.CanUnlock;
			BtnStop.Enabled = mCore.CanFeedHold;
			BtnResume.Enabled = mCore.CanResumeHold;
			BtnZeroing.Enabled = mCore.CanDoZeroing;
			foreach (Control item in CustomButtonArea.Controls)
			{
                if (item is CustomButtonIB ib)
                    ib.RefreshEnabled();
                else if (item == alignShortcut)
                    alignShortcut.RefreshAvailability(mCore.HasProgram && mCore.CanLoadNewFile && !CustomButtonArea.ButtonPositionUnlocked);
                else if (item is OutlineShortcutButton outline)
                    outline.RefreshAvailability(mCore.CanRunOutlineTrace && !CustomButtonArea.ButtonPositionUnlocked);
            }
				

			ResumeLayout();
		}

		void BtnGoHomeClick(object sender, EventArgs e)
		{
			mCore.GrblHoming();
		}
		void BtnResetClick(object sender, EventArgs e)
		{
			mCore.GrblReset();
		}
		void BtnStopClick(object sender, EventArgs e)
		{
			mCore.FeedHold(false);
		}
		void BtnResumeClick(object sender, EventArgs e)
		{
			mCore.CycleStartResume(false);
		}

		private void BtnUnlockClick(object sender, EventArgs e)
		{
			mCore.GrblUnlock();
		}

		private void addCustomButtonToolStripMenuItem_Click(object sender, EventArgs e)
		{
			CustomButtonForm.CreateAndShowDialog(ParentForm);
			RefreshCustomButtons();
		}

		private void RefreshCustomButtons()
		{
			if (alignShortcut != null)
                CustomButtonArea.Controls.Remove(alignShortcut);
            if (outlineShortcut != null)
                CustomButtonArea.Controls.Remove(outlineShortcut);
            CustomButtonArea.Controls.Clear();
			foreach (CustomButton cb in CustomButtons.Buttons)
			{
				CustomButtonIB ib = new CustomButtonIB(mCore, cb, this);
                if (!IconsMgr.LegacyIcons)
                {
                    switch (ib.Caption)
                    {
                        case "Frame": IconsMgr.PrepareButton(ib, "custom-framing", BtnStop.Size); break;
                        case "Center": IconsMgr.PrepareButton(ib, "custom-center", BtnStop.Size); break;
                        case "Corner": IconsMgr.PrepareButton(ib, "custom-corner", BtnStop.Size); break;
                        case "Focus": IconsMgr.PrepareButton(ib, "custom-focus", BtnStop.Size); break;
                        case "Blink": IconsMgr.PrepareButton(ib, "custom-blink", BtnStop.Size); break;
                    }
                    string mdiIconCode = $"mdi-{ib.Caption}";
                    if (IconsMgr.IconsLoader.Contains(mdiIconCode))
                    {
                        IconsMgr.PrepareButton(ib, mdiIconCode, BtnStop.Size);
                    }
                }
                CustomButtonArea.Controls.Add(ib);
			}
            if (alignShortcut != null)
                CustomButtonArea.Controls.Add(alignShortcut);
            if (outlineShortcut != null)
                CustomButtonArea.Controls.Add(outlineShortcut);
        }

        public List<CustomButtonIB> CustomImageButtons
        {
            get
            {
                List<CustomButtonIB> rv = new List<CustomButtonIB>();
                foreach (Control c in CustomButtonArea.Controls)
                    if (c is CustomButtonIB)
                        rv.Add(c as CustomButtonIB);
                return rv;
            }
        }
        public class CustomButtonIB : UserControls.ImageButton
        {
            private GrblCore Core;
            private LaserGRBL.CustomButton cb;
            PreviewForm form;
            private ToolTip tt;
            private ContextMenuStrip cms;
            private bool mDrawDisabled = true;

            public CustomButtonIB(GrblCore Core, LaserGRBL.CustomButton cb, PreviewForm form)
            {
                // TODO: Complete member initialization
                this.Core = Core;
                this.cb = cb;
                this.form = form;
                this.tt = new ToolTip();

                Image = cb.Image;
                Tag = cb;

                //ContextMenuStrip = MNRemEditCB;
                SizingMode = UserControls.ImageButton.SizingModes.FixedSize;
                BorderStyle = IconsMgr.LegacyIcons ? BorderStyle.FixedSingle : BorderStyle.None;
                RoundedBorders = true;

                Size = new Size(49, 49);
                Margin = new Padding(2);
                this.Caption = cb.Caption;
                tt.SetToolTip(this, cb.ToolTip);


                cms = new ContextMenuStrip();
                cms.Items.Add(Strings.CustomButtonRemove, null, RemoveButton_Click);
                cms.Items.Add(Strings.CustomButtonEdit, null, EditButton_Click);

                ContextMenuStrip = cms;
            }

            private bool PositionUnlocked
            {
                get
                {
                    MyFlowPanel panel = Parent as MyFlowPanel;
                    return panel != null && panel.ButtonPositionUnlocked;
                }
            }


            protected override void Dispose(bool disposing)
            {
                tt.SetToolTip(this, null);
                base.Dispose(disposing);
            }

            public CustomButton CustomButton
            { get { return Tag as CustomButton; } }

            internal void RefreshEnabled()
            {
                bool disabled = !CustomButton.EnabledNow(Core) || PositionUnlocked;
                if (mDrawDisabled != disabled)
                {
                    mDrawDisabled = disabled;
                    Refresh();
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);


                Rectangle r = new Rectangle(0, 0, e.ClipRectangle.Width - 1, e.ClipRectangle.Height - 1);

                if (PositionUnlocked)
                {
                    using (Pen p = new Pen(Color.FromArgb(150, 135, 206, 250)))
                    {
                        e.Graphics.DrawRectangle(p, r);
                        for (int i = 0; i < 2 * Math.Max(r.Width, r.Height); i += 5)
                            e.Graphics.DrawLine(p, i, 0, 0, i);
                    }
                }
            }

            protected override bool DrawDisabled()
            {
                return mDrawDisabled;
            }

            protected override void OnClick(EventArgs e)
            { PerformClick(e); }

            private bool mEmulateMouseInside;
            public bool EmulateMouseInside
            {
                get { return mEmulateMouseInside; }
                set { mEmulateMouseInside = value; Invalidate(); }
            }

            public override bool IsMouseInside()
            {
                return EmulateMouseInside || base.IsMouseInside();
            }

            private bool on;
            public void PerformClick(EventArgs e)
            {
                if (((MouseEventArgs)e).Button != MouseButtons.Left)
                    return;

                if (mDrawDisabled || !CustomButton.EnabledNow(Core))
                    return;

                if (cb.ButtonType == CustomButton.ButtonTypes.Button && !PositionUnlocked)
                    Core.ExecuteCustomCode(cb.GCode);

                if (cb.ButtonType == CustomButton.ButtonTypes.TwoStateButton && !PositionUnlocked)
                {
                    on = !on;
                    Core.ExecuteCustomCode(on ? cb.GCode : cb.GCode2);
                    BackColor = on ? ColorScheme.PressedButtons : Parent.BackColor;
                }

                base.OnClick(e);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                _mX = e.X;
                _mY = e.Y;
                this._isDragging = false;

                PerformMouseDown(e);
            }

            public void PerformMouseDown(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left)
                    return;

                if (mDrawDisabled || !CustomButton.EnabledNow(Core))
                    return;

                if (cb.ButtonType == CustomButton.ButtonTypes.PushButton && !PositionUnlocked)
                {
                    Core.ExecuteCustomCode(cb.GCode);
                    BackColor = ColorScheme.PressedButtons;
                }

                base.OnMouseDown(e);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                _isDragging = false;
                PerformMouseUp(e);
            }

            public void PerformMouseUp(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left)
                    return;

                if (mDrawDisabled || !CustomButton.EnabledNow(Core))
                    return;

                if (cb.ButtonType == CustomButton.ButtonTypes.PushButton && !PositionUnlocked)
                {
                    Core.ExecuteCustomCode(cb.GCode2);
                    BackColor = Parent.BackColor;
                }

                base.OnMouseUp(e);
            }

            private void RemoveButton_Click(object sender, EventArgs e)
            {
                if (MessageBox.Show(Strings.BoxDeleteCustomButtonText, Strings.BoxDeleteCustomButtonTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                {
                    CustomButtons.Remove(CustomButton);
                    CustomButtons.SaveFile();
                    form.RefreshCustomButtons();
                }
            }

            private void EditButton_Click(object sender, EventArgs e)
            {
                CustomButtonForm.CreateAndShowDialog(ParentForm, CustomButton);
                form.RefreshCustomButtons();
            }


            #region DragDrop


            //Check radius for begin drag n drop
            //public bool AllowDrag { get; set; }
            private bool _isDragging = false;
            private int _DDradius = 40;
            private int _mX = 0;
            private int _mY = 0;

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (!_isDragging)
                {
                    // This is a check to see if the mouse is moving while pressed.
                    // Without this, the DragDrop is fired directly when the control is clicked, now you have to drag a few pixels first.
                    if (e.Button == MouseButtons.Left && _DDradius > 0 && PositionUnlocked)
                    {
                        int num1 = _mX - e.X;
                        int num2 = _mY - e.Y;
                        if (((num1 * num1) + (num2 * num2)) > _DDradius)
                        {
                            DoDragDrop(this, DragDropEffects.Move);
                            _isDragging = true;
                            return;
                        }
                    }
                    base.OnMouseMove(e);
                }
            }

            #endregion

        }

        private class MyFlowPanel : FlowLayoutPanel
		{
			public delegate void OrderChangedDlg(int oldindex, int newindex);
			public event OrderChangedDlg OrderChanged;

			public MyFlowPanel()
			{
				AllowDrop = true;
				ResizeRedraw = true;
			}

			protected override void OnControlAdded(ControlEventArgs e)
			{
				base.OnControlAdded(e);
				Invalidate();
			}
			protected override void OnControlRemoved(ControlEventArgs e)
			{
				base.OnControlRemoved(e);
				Invalidate();
			}

			protected override void OnPaintBackground(PaintEventArgs e)
			{
				e.Graphics.Clear(ColorScheme.FormBackColor);
				if (Controls.Count == 0)
				{
					string text = Strings.AddCustomButtonsHint;
					SizeF size = e.Graphics.MeasureString(text, Font);
					e.Graphics.DrawString(text, Font, Brushes.DarkGray, (Width - size.Width) / 2, (Height - size.Height) / 2);
				}
			}

			protected override void OnDragEnter(DragEventArgs drgevent)
			{
				CustomButtonIB btn = (CustomButtonIB)drgevent.Data.GetData(typeof(CustomButtonIB));
				if (btn != null)
					drgevent.Effect = DragDropEffects.Move;
				else
					drgevent.Effect = DragDropEffects.None;

				base.OnDragEnter(drgevent);
			}

			int dragInsertIndex = -1;

			public bool ButtonPositionUnlocked { get; internal set; }

			protected override void OnDragOver(DragEventArgs drgevent)
			{
				MyFlowPanel dst = this;

				Point p = dst.PointToClient(new Point(drgevent.X, drgevent.Y));
				Control item = dst.GetChildAtPoint(p);

				if (item == null) // move the point a bit to the left, if the cursor is between two buttons
				{
					p.X -= 6;
					item = dst.GetChildAtPoint(p);
				}

				if (item != null)
				{
					int currentIndex = dst.Controls.GetChildIndex(item, false);

					Point pRelativeToControl = item.PointToClient(new Point(drgevent.X, drgevent.Y));
					double xInPercent = pRelativeToControl.X / (double)item.Width * 100.0;
					bool isLastItem = false;

					if (item is CustomButtonIB && xInPercent > 50.0)
					{
						if (++currentIndex >= dst.Controls.Count)
						{
							item = dst.Controls[dst.Controls.Count - 1];
							isLastItem = true;
						}
						else
						{
							item = dst.Controls[currentIndex];
						}
					}

					if (item != null && (dragInsertIndex == -1 || currentIndex != dragInsertIndex))
					{
						using (Graphics g = CreateGraphics())
						{
							g.Clear(this.BackColor);
							dragInsertIndex = currentIndex;
							int xPos = item.Location.X - 3;
							if (isLastItem)
							{
								xPos = item.Location.X + item.Width + 1;
							}
							g.FillRectangle(Brushes.CornflowerBlue, xPos, 2, 2, item.Height);
						}
					}
				}


				base.OnDragOver(drgevent);
			}

			protected override void OnDragDrop(DragEventArgs drgevent)
			{
				CustomButtonIB btn = (CustomButtonIB)drgevent.Data.GetData(typeof(CustomButtonIB));
				MyFlowPanel dst = this;
				MyFlowPanel src = btn?.Parent as MyFlowPanel;

				if (btn != null && src != null && dst != null &&  src == dst)
				{
					drgevent.Effect = DragDropEffects.Move;

					int oldindex = dst.Controls.GetChildIndex(btn);		
					OrderChanged?.Invoke(oldindex, dragInsertIndex);
					dragInsertIndex = -1;
				}
				else
				{
					drgevent.Effect = DragDropEffects.None;
					dragInsertIndex = -1;
				}

				base.OnDragDrop(drgevent);
			}

			protected override void OnDragLeave(EventArgs e)
			{
				dragInsertIndex = -1;
				using (Graphics g = CreateGraphics())
				{
					g.Clear(this.BackColor);
				}

				base.OnDragLeave(e);
			}

		}


		internal void OnColorChange()
		{
            GrblPanel.OnColorChange();
            outlineShortcut?.UpdateGlyph();
            alignShortcut?.UpdateGlyph();
		}

		private void BtnZeroing_Click(object sender, EventArgs e)
		{
			mCore.SetNewZero();
		}

		private void exportCustomButtonsToolStripMenuItem_Click(object sender, EventArgs e)
		{
			CustomButtons.Export(ParentForm);
		}

		private void importCustomButtonsToolStripMenuItem_Click(object sender, EventArgs e)
		{
			ImportButton();
		}

		public void ImportButton(string filename = null)
		{
			if (CustomButtons.Import(ParentForm, filename))
			{
				RefreshCustomButtons();
				CustomButtons.SaveFile();
			}
		}

		private void MNAddCB_Opening(object sender, CancelEventArgs e)
		{
			exportCustomButtonsToolStripMenuItem.Enabled = CustomButtons.Count > 0;
		}

		private void MnUnlockButtonClick(object sender, EventArgs e)
		{
			MnLockButton.Checked = !MnLockButton.Checked;
			CustomButtonArea.ButtonPositionUnlocked = !MnLockButton.Checked;
			Refresh();
		}

		
	}

}
