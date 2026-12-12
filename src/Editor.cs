using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShellDateEditor {
    internal sealed class DateBox : TextBox {
        internal DateBox(int digits) {
            MaxLength=digits;
            TextAlign=HorizontalAlignment.Center;
            ImeMode=System.Windows.Forms.ImeMode.Disable;
            ShortcutsEnabled=true;
        }
        protected override void OnKeyPress(KeyPressEventArgs e) {
            if (!Char.IsControl(e.KeyChar) && (e.KeyChar<'0' || e.KeyChar>'9')) e.Handled=true;
            base.OnKeyPress(e);
        }
    }
    internal sealed class TimeSpin : NumericUpDown {
        internal TimeSpin(int max, int initial) {
            Minimum=0; Maximum=max; DecimalPlaces=0; Increment=1;
            TextAlign=HorizontalAlignment.Center; InterceptArrowKeys=false;
            ThousandsSeparator=false; ImeMode=System.Windows.Forms.ImeMode.Disable;
            foreach (Control control in Controls) {
                TextBox box=control as TextBox;
                if (box==null) continue;
                box.MaxLength=2;
                box.ImeMode=System.Windows.Forms.ImeMode.Disable;
                box.KeyPress += delegate(object sender, KeyPressEventArgs e) {
                    if (!Char.IsControl(e.KeyChar) && (e.KeyChar<'0' || e.KeyChar>'9')) e.Handled=true;
                };
            }
            Value=initial;
            UpdateEditText();
        }
        internal bool TryRead(out int value) { return DateRules.TryNumber(Text,0,(int)Maximum,out value); }
        internal void Normalize() { ValidateEditText(); }
        protected override void ValidateEditText() {
            int value;
            // Retain invalid user text so it can be corrected instead of silently clamping it.
            if (!TryRead(out value)) return;
            UserEdit=false;
            Value=value;
            UpdateEditText();
        }
        protected override void UpdateEditText() {
            UserEdit=false;
            string formatted=((int)Value).ToString("00",CultureInfo.InvariantCulture);
            if (Text!=formatted) { ChangingText=true; Text=formatted; }
        }
        private void Step(int delta) {
            int value;
            if (!TryRead(out value)) { System.Media.SystemSounds.Beep.Play(); return; }
            value=Math.Max(0,Math.Min((int)Maximum,value+delta));
            UserEdit=false; Value=value; UpdateEditText();
        }
        public override void UpButton() { Step(1); }
        public override void DownButton() { Step(-1); }
    }

    internal static class Navigation {
        // Indices: year, month, day, hour, minute, second.
        internal const int None=-1, Apply=-2, NextControl=-3, PreviousControl=-4;
        internal static int Target(int current, Keys key, bool shift) {
            switch (key) {
                case Keys.Left: return current>0 ? current-1 : None;
                case Keys.Right: return current<5 ? current+1 : None;
                case Keys.Up: return current>=3 ? current-3 : None;
                case Keys.Down: return current<3 ? current+3 : None;
                case Keys.Tab:
                    if (shift) return current>0 ? current-1 : PreviousControl;
                    return current<5 ? current+1 : NextControl;
                case Keys.Enter:
                    if (current==2) return Apply;
                    if (current==0 || current==1 || current==3 || current==4) return current+1;
                    return None;
                default: return None;
            }
        }
    }

    internal sealed class EditorForm : Form, IMessageFilter {
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);
        private readonly StampKind kind;
        private readonly List<ItemStamp> items=new List<ItemStamp>();
        private readonly DateBox[] dates=new DateBox[3];
        private readonly TimeSpin[] times=new TimeSpin[3];
        private readonly Control[] fields=new Control[6];
        private readonly CheckBox common;
        private readonly Button ok, cancel;
        private readonly bool multi;
        private readonly int[] initialTime;
        private bool ready, internalChange, applying, filterInstalled;

        internal EditorForm(StampKind kind, string[] paths) {
            this.kind=kind;
            if (paths==null || paths.Length==0) throw new ArgumentException("변경할 항목이 없습니다.");
            // Read the original timestamps before accepting any edits. Do not silently skip errors.
            foreach (string path in paths) {
                try { items.Add(new ItemStamp(path,kind)); }
                catch (Exception ex) { throw new InvalidOperationException("선택 항목을 읽을 수 없습니다.\r\n\r\n"+path+"\r\n"+ex.Message,ex); }
            }
            multi=items.Count>1;
            DateTime first=items[0].Local;
            initialTime=new int[] {first.Hour,first.Minute,first.Second};
            SuspendLayout();
            Text=Names.Verb(kind);
            Font=new Font("Malgun Gothic",9f,FontStyle.Regular);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=System.Windows.Forms.AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false; MinimizeBox=false; ShowIcon=false; ShowInTaskbar=true;
            StartPosition=FormStartPosition.Manual;
            TopMost=true; KeyPreview=true;
            ClientSize=new Size(340,multi?249:185);
            AutoValidate=System.Windows.Forms.AutoValidate.Disable;
            Label count=MakeLabel(String.Format(CultureInfo.InvariantCulture,"선택한 항목: {0}개",items.Count),16,12,308,20);
            count.AutoEllipsis=true;
            if (!multi) {
                string pathName=items[0].Path.TrimEnd('\\');
                string name=pathName.Substring(pathName.LastIndexOf('\\')+1);
                if (!String.IsNullOrEmpty(name)) count.Text=name;
                ToolTip tip=new ToolTip(); tip.SetToolTip(count,items[0].Path); Disposed+=delegate { tip.Dispose(); };
            }
            MakeLabel("날짜 (년 - 월 - 일)",16,37,308,20);
            int[] xs={16,136,238}; int[] widths={94,76,76};
            for (int i=0;i<3;i++) {
                dates[i]=new DateBox(i==0?4:2);
                dates[i].SetBounds(xs[i],60,widths[i],25);
                dates[i].TabIndex=i; fields[i]=dates[i]; Controls.Add(dates[i]);
                int index=i;
                dates[i].TextChanged += delegate { DateChanged(index); };
                dates[i].Leave += delegate { NormalizeDate(index); };
            }
            Separator("-",110,60,26); Separator("-",212,60,26);
            dates[0].Text=Preferences.LoadYear().ToString("0000",CultureInfo.InvariantCulture);
            MakeLabel("시간 (시 : 분 : 초)",16,96,308,20);
            for (int i=0;i<3;i++) {
                times[i]=new TimeSpin(i==0?23:59,initialTime[i]);
                times[i].SetBounds(xs[i],119,widths[i],25);
                times[i].TabIndex=i+3; fields[i+3]=times[i]; Controls.Add(times[i]);
                int index=i;
                times[i].TextChanged += delegate { TimeChanged(index); };
                times[i].Leave += delegate { times[index].Normalize(); };
            }
            Separator(":",110,119,26); Separator(":",212,119,26);
            common=new CheckBox(); common.Text="모든 항목에 표시된 시각 적용";
            common.SetBounds(16,151,308,23); common.TabIndex=6;
            common.Checked=!multi; common.Visible=multi; common.TabStop=multi; Controls.Add(common);
            if (multi) {
                MakeLabel("첫 항목의 시각을 표시합니다.",16,176,308,18);
                MakeLabel("체크하지 않으면 각 항목의 기존 시각이 유지됩니다.",16,194,308,18);
            }
            int bottom=multi?215:151;
            ok=new Button(); ok.Text="확인"; ok.SetBounds(156,bottom,76,26); ok.TabIndex=7;
            ok.Click += delegate { Apply(); }; Controls.Add(ok);
            cancel=new Button(); cancel.Text="취소"; cancel.SetBounds(238,bottom,76,26); cancel.TabIndex=8;
            cancel.Click += delegate { Close(); }; Controls.Add(cancel);
            // Do not set AcceptButton: Enter in the date row has custom semantics.
            ActiveControl=dates[0];
            ResumeLayout(false);
            ready=true;
        }
        private Label MakeLabel(string text,int x,int y,int width,int height) {
            Label label=new Label(); label.Text=text; label.SetBounds(x,y,width,height); label.TextAlign=ContentAlignment.MiddleLeft; label.TabStop=false; Controls.Add(label); return label;
        }
        private void Separator(string text,int x,int y,int width) {
            Label label=MakeLabel(text,x,y,width,25); label.TextAlign=ContentAlignment.MiddleCenter;
        }
        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            Rectangle area=Screen.FromPoint(Cursor.Position).WorkingArea;
            Location=new Point(area.Left+Math.Max(0,(area.Width-Width)/2),area.Top+Math.Max(0,(area.Height-Height)/2));
            Application.AddMessageFilter(this); filterInstalled=true;
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            Activate(); SetForegroundWindow(Handle);
            FocusField(0);
            // WinForms may select the edit's entire text during its first focus transition.
            BeginInvoke((MethodInvoker)delegate { if (!IsDisposed && dates[0].Focused) { dates[0].SelectionStart=dates[0].TextLength; dates[0].SelectionLength=0; } });
        }
        protected override void OnFormClosed(FormClosedEventArgs e) {
            if (filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled=false; }
            base.OnFormClosed(e);
        }
        protected override void Dispose(bool disposing) {
            if (disposing && filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled=false; }
            base.Dispose(disposing);
        }
        private void FocusField(int index) {
            if (index<0 || index>=fields.Length) return;
            fields[index].Focus();
            if (index<3) { dates[index].SelectionStart=dates[index].TextLength; dates[index].SelectionLength=0; }
            else times[index-3].Select(0,times[index-3].Text.Length);
        }
        private void NormalizeDate(int index) {
            if (!ready || index==0 || internalChange) return;
            int value;
            if (!DateRules.TryNumber(dates[index].Text,1,index==1?12:31,out value)) return;
            string text=value.ToString("00",CultureInfo.InvariantCulture);
            if (text==dates[index].Text) return;
            internalChange=true;
            try { dates[index].Text=text; } finally { internalChange=false; }
        }
        private void DateChanged(int index) {
            if (!ready || internalChange || !dates[index].Focused || index==2) return;
            int value;
            int min=index==0?1601:1, max=index==0?9999:12;
            if (dates[index].TextLength==dates[index].MaxLength && DateRules.TryNumber(dates[index].Text,min,max,out value)) {
                // Auto advance only for year and month; two-digit day stays ready for Enter.
                FocusField(index+1);
            }
        }
        private void TimeChanged(int index) {
            if (!ready || !multi) return;
            int value;
            if (!times[index].TryRead(out value) || value!=initialTime[index]) common.Checked=true;
        }
        public bool PreFilterMessage(ref Message m) {
            if (m.Msg!=0x0100 || !ContainsFocus || applying) return false; // WM_KEYDOWN
            Keys key=(Keys)(int)m.WParam;
            if (key==Keys.Escape) { Close(); return true; }
            if ((Control.ModifierKeys & (Keys.Control|Keys.Alt))!=0) return false;
            int current=-1;
            for (int i=0;i<fields.Length;i++) if (fields[i].ContainsFocus) { current=i; break; }
            if (current<0) return false;
            if (key!=Keys.Left && key!=Keys.Right && key!=Keys.Up && key!=Keys.Down && key!=Keys.Tab && key!=Keys.Enter) return false;
            int target=Navigation.Target(current,key,(Control.ModifierKeys & Keys.Shift)!=0);
            if (target==Navigation.Apply) {
                if (dates[2].TextLength>0) Apply();
                return true;
            }
            if (current<3 && target!=Navigation.None) NormalizeDate(current);
            if (current>=3 && target!=Navigation.None) times[current-3].Normalize();
            if (target>=0) FocusField(target);
            else if (target==Navigation.NextControl) { if (multi) common.Focus(); else ok.Focus(); }
            else if (target==Navigation.PreviousControl) cancel.Focus();
            return true; // Arrow movement is field navigation, not caret movement or time increments.
        }
        private void Invalid(string message,int field) {
            MessageBox.Show(this,message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            FocusField(field);
        }
        private void Apply() {
            if (applying) return;
            int y, mo, d, h=0, mi=0, s=0;
            if (dates[0].TextLength!=4 || !DateRules.TryNumber(dates[0].Text,1601,9999,out y)) { Invalid("올바른 연도를 입력하세요 (1601~9999).",0); return; }
            if (!DateRules.TryNumber(dates[1].Text,1,12,out mo)) { Invalid("올바른 월을 입력하세요 (1~12).",1); return; }
            if (!DateRules.TryNumber(dates[2].Text,1,DateTime.DaysInMonth(y,mo),out d)) { Invalid("올바른 일을 입력하세요.",2); return; }
            bool preserve=multi && !common.Checked;
            if (!preserve) {
                if (!times[0].TryRead(out h)) { Invalid("올바른 시각을 입력하세요. (0~23)",3); return; }
                if (!times[1].TryRead(out mi)) { Invalid("올바른 시각을 입력하세요. (0~59)",4); return; }
                if (!times[2].TryRead(out s)) { Invalid("올바른 시각을 입력하세요. (0~59)",5); return; }
            }
            NormalizeDate(1); NormalizeDate(2);
            long[] targets=new long[items.Count];
            for (int i=0;i<items.Count;i++) {
                try { targets[i]=DateRules.Compose(y,mo,d,h,mi,s,items[i],preserve); }
                catch (Exception ex) { Invalid(items[i].Path+"\r\n\r\n"+ex.Message,2); return; }
            }
            // Validate every target before doing any writes. The file-system writes themselves are not transactional.
            applying=true; UseWaitCursor=true; ok.Enabled=false; cancel.Enabled=false;
            List<string> errors=new List<string>(); int success=0;
            try {
                for (int i=0;i<items.Count;i++) {
                    try { NativeFile.Write(items[i].Path,kind,targets[i]); NativeFile.Notify(items[i].Path); success++; }
                    catch (Exception ex) { errors.Add(items[i].Path+"\r\n"+ex.Message); }
                }
                if (success>0) {
                    try { Preferences.SaveYear(y); }
                    catch (Exception ex) { MessageBox.Show(this,"LastYear could not be saved.\r\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                }
            } finally { applying=false; UseWaitCursor=false; ok.Enabled=true; cancel.Enabled=true; }
            if (errors.Count==0) { Close(); return; }
            string summary=String.Format(CultureInfo.InvariantCulture,"완료: {0}개 / 실패: {1}개",success,errors.Count);
            using (ErrorForm report=new ErrorForm(summary,errors)) report.ShowDialog(this);
            // Leave the editor open for corrections or retry; writes already completed are not rolled back.
        }
    }

    internal sealed class ErrorForm : Form {
        internal ErrorForm(string summary,List<string> errors) {
            Text="일부 항목을 변경하지 못했습니다.";
            Font=new Font("Malgun Gothic",9f); StartPosition=FormStartPosition.CenterParent;
            MinimizeBox=false; MaximizeBox=false; ShowInTaskbar=false; Size=new Size(570,350); MinimumSize=new Size(380,220);
            Label label=new Label(); label.Text=summary; label.Dock=DockStyle.Top; label.Height=33; label.Padding=new Padding(8); Controls.Add(label);
            Button button=new Button(); button.Text="확인"; button.Dock=DockStyle.Bottom; button.Height=30; button.DialogResult=DialogResult.OK; Controls.Add(button);
            TextBox details=new TextBox(); details.Multiline=true; details.ReadOnly=true; details.WordWrap=false; details.ScrollBars=ScrollBars.Both; details.Dock=DockStyle.Fill; details.Text=String.Join("\r\n\r\n",errors.ToArray()); Controls.Add(details);
            details.BringToFront(); AcceptButton=button; CancelButton=button;
        }
    }
}
