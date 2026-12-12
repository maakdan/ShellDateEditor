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
        internal void ResetValue(int value) { UserEdit=false; Value=value; UpdateEditText(); }
        internal void RestoreDraft(string text) { ChangingText=true; Text=text; UserEdit=true; }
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

    // Tracks confirmed writes independently of the displayed index. Going back never
    // un-confirms a write, so a later bulk operation cannot overwrite it accidentally.
    internal sealed class SelectionState {
        private readonly bool[] confirmed;
        internal bool Active { get; private set; }
        internal int Current { get; private set; }
        internal SelectionState(int count) { confirmed=new bool[count]; }
        internal bool IsConfirmed(int index) { return confirmed[index]; }
        internal void Confirm(int index) { confirmed[index]=true; }
        internal List<int> Pending() {
            List<int> result=new List<int>();
            for (int i=0;i<confirmed.Length;i++) if (!confirmed[i]) result.Add(i);
            return result;
        }
        internal void Start() { Active=true; GoToPending(); }
        internal bool GoToPending() {
            List<int> pending=Pending();
            if (pending.Count==0) return false;
            Current=pending[0]; return true;
        }
        internal bool Previous() { if (!Active || Current==0) return false; Current--; return true; }
        internal bool Next() {
            if (Pending().Count==0) return false;
            if (Current+1<confirmed.Length) { Current++; return true; }
            return GoToPending();
        }
    }

    internal sealed class SelectedEntry {
        internal readonly string Path, Name;
        internal readonly ItemStamp Original;
        internal FileMetadata Metadata { get; private set; }
        internal ItemStamp Current { get; private set; }
        private readonly StampKind kind;
        internal SelectedEntry(string path,StampKind kind) {
            Path=path; this.kind=kind;
            string trimmed=path.TrimEnd('\\');
            Name=trimmed.Substring(trimmed.LastIndexOf('\\')+1);
            if (String.IsNullOrEmpty(Name)) Name=path;
            Metadata=NativeFile.ReadMetadata(path);
            Original=new ItemStamp(path,Metadata.Stamp(kind)); Current=Original;
        }
        internal void RecordWrite(long value) {
            // A successful write is still successful if the metadata refresh fails.
            // If possible, display the actual filesystem-rounded timestamp.
            Metadata.SetStamp(kind,value); Current=new ItemStamp(Path,value);
            try {
                FileMetadata refreshed=NativeFile.ReadMetadata(Path);
                ItemStamp actual=new ItemStamp(Path,refreshed.Stamp(kind));
                Metadata=refreshed; Current=actual;
            } catch { }
        }
    }

    internal sealed class SelectionGrid : ListView {
        internal SelectionGrid(IList<SelectedEntry> entries) {
            View=System.Windows.Forms.View.Details; FullRowSelect=true; GridLines=true;
            HeaderStyle=ColumnHeaderStyle.Nonclickable; HideSelection=true; MultiSelect=false;
            ShowItemToolTips=true; UseCompatibleStateImageBehavior=false;
            Columns.Add("파일/폴더 이름",300); Columns.Add("수정한 날짜",175);
            Columns.Add("만든 날짜",175); Columns.Add("크기",125,HorizontalAlignment.Right);
            BeginUpdate();
            try {
                foreach (SelectedEntry entry in entries) {
                    FileMetadata info=entry.Metadata;
                    ListViewItem row=new ListViewItem(entry.Name);
                    row.SubItems.Add(FormatStamp(info.Modified)); row.SubItems.Add(FormatStamp(info.Created));
                    row.SubItems.Add(info.IsDirectory ? "— (폴더)" : info.Size.ToString("N0",CultureInfo.CurrentCulture)+" B");
                    row.ToolTipText=entry.Path; Items.Add(row);
                }
            } finally { EndUpdate(); }
        }
        private static string FormatStamp(long value) {
            try { return DateTime.FromFileTimeUtc(value).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture); }
            catch { return "—"; }
        }
    }

    // Native list view in a non-activating owned window. Unlike a plain text tooltip,
    // long selections remain scrollable and the date textbox retains keyboard focus.
    internal sealed class SelectionPopup : Form {
        internal SelectionPopup(IList<SelectedEntry> entries,Rectangle anchor) {
            Font=new Font("Malgun Gothic",9f); AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.FixedSingle; ShowInTaskbar=false; ControlBox=false;
            StartPosition=FormStartPosition.Manual; TopMost=true;
            Rectangle area=Screen.FromRectangle(anchor).WorkingArea;
            int width=Math.Min(815,area.Width-12), height=Math.Min(Math.Min(330,Math.Max(95,50+entries.Count*23)),area.Height-12);
            Size=new Size(width,height);
            SelectionGrid grid=new SelectionGrid(entries); grid.Dock=DockStyle.Fill; grid.TabStop=false; Controls.Add(grid);
            int x=Math.Max(area.Left,Math.Min(anchor.Right-Width,area.Right-Width));
            int y=anchor.Bottom+2;
            if (y+Height>area.Bottom) y=Math.Max(area.Top,anchor.Top-Height-2);
            Location=new Point(x,y);
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams {
            get { CreateParams p=base.CreateParams; p.ExStyle|=0x08000000|0x00000080; return p; }
        }
        protected override void WndProc(ref Message m) {
            if (m.Msg==0x0021) { m.Result=(IntPtr)3; return; } // MA_NOACTIVATE
            base.WndProc(ref m);
        }
    }

    internal enum RemainingChoice { ContinueIndividual, DateOnly, DateAndTime }
    internal sealed class RemainingForm : Form {
        internal RemainingChoice Choice { get; private set; }
        internal RemainingForm(SelectedEntry current,IList<SelectedEntry> remaining) {
            Choice=RemainingChoice.ContinueIndividual;
            Text="개별 수정 해제 확인"; Font=new Font("Malgun Gothic",9f);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            StartPosition=FormStartPosition.CenterParent; ShowInTaskbar=false; MinimizeBox=false; MaximizeBox=false;
            ClientSize=new Size(815,380); MinimumSize=new Size(620,310);
            Label notice=new Label(); notice.SetBounds(12,10,791,100);
            notice.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            notice.Text="개별 수정하기를 해제하고 확인을 누르셨습니다.\r\n현재 항목은 이미 저장되었습니다: "+current.Name+"\r\n적용된 값: "+current.Current.Local.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)+
                "\r\n아직 확정하지 않은 "+remaining.Count.ToString(CultureInfo.InvariantCulture)+"개 항목에 이 값을 일괄 적용하시겠습니까?\r\n날짜만 적용하면 아래 각 항목의 기존 시각은 유지됩니다.";
            Controls.Add(notice);
            SelectionGrid grid=new SelectionGrid(remaining); grid.SetBounds(12,116,791,210);
            grid.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right; Controls.Add(grid);
            Button date=ChoiceButton("날짜만 일괄 적용",RemainingChoice.DateOnly,308,339,148);
            Button both=ChoiceButton("날짜·시간 일괄 적용",RemainingChoice.DateAndTime,462,339,170);
            Button keep=ChoiceButton("개별 수정 계속",RemainingChoice.ContinueIndividual,638,339,165);
            // Esc, X and initial focus all select the non-bulk path.
            CancelButton=keep; AcceptButton=keep; ActiveControl=keep;
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            Rectangle area=Screen.FromControl(this).WorkingArea;
            if (Width>area.Width || Height>area.Height) {
                MinimumSize=new Size(Math.Min(MinimumSize.Width,area.Width),Math.Min(MinimumSize.Height,area.Height));
                Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
            }
            Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Math.Max(area.Top,Math.Min(Top,area.Bottom-Height)));
        }
        private Button ChoiceButton(string text,RemainingChoice value,int x,int y,int width) {
            Button button=new Button(); button.Text=text; button.SetBounds(x,y,width,29);
            button.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            button.Click+=delegate { Choice=value; DialogResult=DialogResult.OK; Close(); };
            Controls.Add(button); return button;
        }
    }

    internal sealed class EditorForm : Form, IMessageFilter {
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);
        private readonly StampKind kind;
        private readonly List<SelectedEntry> items=new List<SelectedEntry>();
        private readonly SelectionState sequence;
        private readonly DateBox[] dates=new DateBox[3];
        private readonly TimeSpin[] times=new TimeSpin[3];
        private readonly Control[] fields=new Control[6];
        private readonly CheckBox common, individual;
        private readonly Button ok,cancel,previous,selectionHelp,individualHelp;
        private readonly Label header,dateLabel,timeLabel,timeHint,yearOriginal;
        private readonly Panel yearHost;
        private readonly ToolTip tips=new ToolTip();
        private readonly Timer popupTimer=new Timer();
        private SelectionPopup popup;
        private int popupOutsideTicks;
        private readonly bool multi;
        private bool ready,internalChange,applying,filterInstalled;
        private sealed class Draft {
            internal readonly string[] Date,Time;
            internal readonly bool YearEdited;
            internal Draft(string[] date,string[] time,bool yearEdited) { Date=date; Time=time; YearEdited=yearEdited; }
        }
        private readonly Dictionary<int,Draft> drafts=new Dictionary<int,Draft>();
        private bool yearEdited;

        internal EditorForm(StampKind kind,string[] paths) {
            this.kind=kind;
            if (paths==null || paths.Length==0) throw new ArgumentException("변경할 항목이 없습니다.");
            foreach (string path in paths) {
                try { items.Add(new SelectedEntry(path,kind)); }
                catch (Exception ex) { throw new InvalidOperationException("선택 항목을 읽을 수 없습니다.\r\n\r\n"+path+"\r\n"+ex.Message,ex); }
            }
            multi=items.Count>1; sequence=new SelectionState(items.Count);
            DateTime first=items[0].Current.Local;
            SuspendLayout(); Text=Names.Verb(kind); Font=new Font("Malgun Gothic",9f);
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=false; MinimizeBox=false;
            ShowIcon=false; ShowInTaskbar=true; StartPosition=FormStartPosition.Manual;
            TopMost=true; KeyPreview=true; ClientSize=new Size(multi?610:462,multi?244:185);
            AutoValidate=System.Windows.Forms.AutoValidate.Disable;
            header=MakeLabel("",16,11,ClientSize.Width-(multi?65:32),24); header.AutoEllipsis=true;
            selectionHelp=CreateHelpButton(multi?572:424,11); selectionHelp.Visible=multi;
            selectionHelp.AccessibleName="선택된 파일/폴더 목록";
            selectionHelp.MouseEnter+=delegate { ShowSelectionPopup(); };
            selectionHelp.Click+=delegate { ShowSelectionPopup(); };
            dateLabel=MakeLabel("날짜 (년 - 월 - 일)",16,38,ClientSize.Width-32,20);
            int[] xs={16,236,348}; int[] widths={194,88,88};
            yearHost=new Panel(); yearHost.SetBounds(xs[0],60,widths[0],27); yearHost.BorderStyle=BorderStyle.FixedSingle;
            yearHost.BackColor=SystemColors.Window; yearHost.TabIndex=0; yearHost.TabStop=false; Controls.Add(yearHost);
            yearOriginal=new Label(); yearOriginal.AutoSize=false; yearOriginal.TextAlign=ContentAlignment.MiddleCenter;
            yearOriginal.ForeColor=SystemColors.GrayText; yearOriginal.SetBounds(1,0,121,25); yearHost.Controls.Add(yearOriginal);
            yearOriginal.Click+=delegate { FocusField(0); };
            yearHost.Click+=delegate { FocusField(0); };
            for (int i=0;i<3;i++) {
                dates[i]=new DateBox(i==0?4:2); dates[i].TabIndex=i; fields[i]=dates[i];
                if (i==0) { dates[i].BorderStyle=BorderStyle.None; dates[i].SetBounds(122,4,67,20); yearHost.Controls.Add(dates[i]); }
                else { dates[i].SetBounds(xs[i],60,widths[i],27); Controls.Add(dates[i]); }
                int index=i;
                dates[i].TextChanged+=delegate { DateChanged(index); };
                dates[i].Leave+=delegate { NormalizeDate(index); };
            }
            yearHost.Resize+=delegate { SetYearPrefix(!yearEdited); };
            dates[0].FontChanged+=delegate { SetYearPrefix(!yearEdited); };
            Separator("-",210,60,26); Separator("-",324,60,24);
            dates[0].Text=Preferences.LoadYear().ToString("0000",CultureInfo.InvariantCulture);
            timeLabel=MakeLabel("시간 (시 : 분 : 초)",16,97,ClientSize.Width-32,20);
            for (int i=0;i<3;i++) {
                int value=i==0?first.Hour:i==1?first.Minute:first.Second;
                times[i]=new TimeSpin(i==0?23:59,value);
                times[i].SetBounds(xs[i],120,widths[i],27); times[i].TabIndex=i+3; fields[i+3]=times[i]; Controls.Add(times[i]);
                int index=i;
                times[i].TextChanged+=delegate { TimeChanged(index); };
                times[i].Leave+=delegate { times[index].Normalize(); };
            }
            Separator(":",210,120,26); Separator(":",324,120,24);
            common=new CheckBox(); common.Text="모든 항목에 표시된 시각 적용";
            common.SetBounds(16,151,325,23); common.TabIndex=6; common.Checked=!multi; Controls.Add(common);
            timeHint=MakeLabel("",16,177,ClientSize.Width-32,23);
            int bottom=multi?211:151;
            individual=new CheckBox(); individual.Text="다중 선택된 파일/폴더 각각 수정하기";
            individual.SetBounds(16,bottom,292,26); individual.TabIndex=7; individual.Visible=multi; Controls.Add(individual);
            individualHelp=CreateHelpButton(310,bottom+1); individualHelp.Visible=multi;
            individualHelp.AccessibleName="개별 수정 도움말";
            string explanation="체크되지 않을 시의 기본값은 일괄 수정이며, 이를 체크하고 확인을 누를 시 순서대로 현재 다중 선택된 파일/폴더를 하나하나 수정하게 됩니다.\r\n개별 수정 중 해제 후 확인하면 현재 항목을 저장한 뒤 남은 항목의 일괄 적용 여부를 묻습니다.";
            tips.AutoPopDelay=30000; tips.InitialDelay=300; tips.ReshowDelay=100;
            tips.SetToolTip(individualHelp,explanation); tips.SetToolTip(individual,explanation);
            individualHelp.Click+=delegate { tips.Show(explanation,individualHelp,0,individualHelp.Height,15000); };
            individual.CheckedChanged+=delegate {
                if (ready && !internalChange) {
                    if (!IndividualView) for (int i=0;i<3;i++) TimeChanged(i);
                    RenderHeader();
                }
            };
            previous=new Button(); previous.Text="이전"; previous.SetBounds(364,bottom,72,27);
            previous.TabIndex=8; previous.Visible=multi; previous.Click+=delegate { GoPrevious(); }; Controls.Add(previous);
            ok=new Button(); ok.Text="확인"; ok.SetBounds(ClientSize.Width-170,bottom,72,27);
            ok.TabIndex=9; ok.Click+=delegate { Apply(); }; Controls.Add(ok);
            cancel=new Button(); cancel.Text="취소"; cancel.SetBounds(ClientSize.Width-90,bottom,74,27);
            cancel.TabIndex=10; cancel.Click+=delegate { Close(); }; Controls.Add(cancel);
            popupTimer.Interval=100; popupTimer.Tick+=delegate { CheckPopupPointer(); };
            // Deliberately no AcceptButton: only day Enter and the focused OK submit.
            ActiveControl=dates[0]; ResumeLayout(false); ready=true; RenderHeader();
        }
        private bool IndividualView { get { return multi && (sequence.Active || individual.Checked); } }
        private int DisplayIndex { get { return sequence.Active ? sequence.Current : 0; } }
        private Label MakeLabel(string text,int x,int y,int width,int height) {
            Label label=new Label(); label.Text=text; label.SetBounds(x,y,width,height); label.TextAlign=ContentAlignment.MiddleLeft;
            label.TabStop=false; Controls.Add(label); return label;
        }
        private void Separator(string text,int x,int y,int width) { MakeLabel(text,x,y,width,27).TextAlign=ContentAlignment.MiddleCenter; }
        private Button CreateHelpButton(int x,int y) {
            Button b=new Button(); b.Text="?"; b.SetBounds(x,y,22,23); b.TabStop=false; Controls.Add(b); return b;
        }
        private string CountText() {
            int folders=0; foreach (SelectedEntry item in items) if (item.Metadata.IsDirectory) folders++;
            int files=items.Count-folders;
            if (folders==0) return "총 "+files+"개 파일";
            if (files==0) return "총 "+folders+"개 폴더";
            return "총 "+items.Count+"개 항목 (파일 "+files+"개, 폴더 "+folders+"개)";
        }
        private void RenderHeader() {
            SelectedEntry item=items[DisplayIndex]; bool confirmed=sequence.IsConfirmed(DisplayIndex);
            if (!multi) header.Text=item.Name;
            else if (IndividualView) header.Text=(DisplayIndex+1)+" / "+items.Count+"  ·  "+item.Name+(confirmed?"  (저장됨)":"");
            else header.Text=CountText();
            tips.SetToolTip(header,(!multi || IndividualView)?item.Path:CountText());
            dateLabel.Text=confirmed && IndividualView ? "날짜 (수정 이전: "+item.Original.Local.ToString("yyyy - MM - dd",CultureInfo.InvariantCulture)+")" : "날짜 (년 - 월 - 일)";
            timeLabel.Text=confirmed && IndividualView ? "시간 (수정 이전: "+item.Original.Local.ToString("HH : mm : ss",CultureInfo.InvariantCulture)+")" : "시간 (시 : 분 : 초)";
            bool showCommon=multi && !IndividualView;
            common.Visible=showCommon; common.TabStop=showCommon;
            timeHint.Visible=multi;
            timeHint.Text=IndividualView ? "현재 항목만 수정합니다. 취소해도 이미 저장된 항목은 유지됩니다." :
                "첫 항목 기준의 원래 연도·시각입니다. 시각 미변경 시 각 항목의 시각을 유지합니다.";
            previous.Enabled=sequence.Active && sequence.Current>0 && !applying;
            yearOriginal.Text="(원래 값: "+item.Original.Local.Year.ToString("0000",CultureInfo.InvariantCulture)+")";
            tips.SetToolTip(yearOriginal, multi && !IndividualView ? "첫 번째 항목의 변경 전 연도입니다." : "이 작업을 시작하기 전의 연도입니다.");
            SetYearPrefix(!yearEdited);
        }
        private void SetYearPrefix(bool visible) {
            // Keep the real textbox numeric; the read-only prefix is not part of the input.
            yearOriginal.Visible=visible;
            int width=yearHost.ClientSize.Width,height=yearHost.ClientSize.Height;
            int split=(int)Math.Round(width*0.635);
            yearOriginal.SetBounds(1,0,Math.Max(1,split-1),height);
            dates[0].Left=visible?split:2;
            dates[0].Width=Math.Max(20,width-dates[0].Left-2);
            dates[0].Top=Math.Max(0,(height-dates[0].Height)/2);
        }
        private void ShowSelectionPopup() {
            if (!multi || applying || IsDisposed || !Visible) return;
            if (popup!=null && !popup.IsDisposed) return;
            popupOutsideTicks=0;
            popup=new SelectionPopup(items,selectionHelp.RectangleToScreen(selectionHelp.ClientRectangle));
            popup.Show(this); popupTimer.Start();
        }
        private void CheckPopupPointer() {
            if (popup==null || popup.IsDisposed || !Visible) { HideSelectionPopup(); return; }
            Point mouse=Cursor.Position;
            Rectangle anchor=selectionHelp.RectangleToScreen(selectionHelp.ClientRectangle);
            if (anchor.Contains(mouse) || popup.Bounds.Contains(mouse)) { popupOutsideTicks=0; return; }
            if (++popupOutsideTicks>=3) HideSelectionPopup();
        }
        private void HideSelectionPopup() {
            popupTimer.Stop();
            if (popup!=null) { SelectionPopup old=popup; popup=null; if (!old.IsDisposed) { old.Close(); old.Dispose(); } }
        }
        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e); Rectangle area=Screen.FromPoint(Cursor.Position).WorkingArea;
            Location=new Point(area.Left+Math.Max(0,(area.Width-Width)/2),area.Top+Math.Max(0,(area.Height-Height)/2));
            Application.AddMessageFilter(this); filterInstalled=true;
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e); Activate(); SetForegroundWindow(Handle); FocusField(0);
            BeginInvoke((MethodInvoker)delegate { if (!IsDisposed && dates[0].Focused) { dates[0].SelectionStart=dates[0].TextLength; dates[0].SelectionLength=0; } });
        }
        protected override void OnFormClosed(FormClosedEventArgs e) {
            HideSelectionPopup();
            if (filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled=false; }
            base.OnFormClosed(e);
        }
        protected override void Dispose(bool disposing) {
            if (disposing && !IsDisposed) {
                if (filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled=false; }
                HideSelectionPopup(); popupTimer.Dispose(); tips.Dispose();
            }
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
            int value; if (!DateRules.TryNumber(dates[index].Text,1,index==1?12:31,out value)) return;
            string text=value.ToString("00",CultureInfo.InvariantCulture);
            if (text==dates[index].Text) return;
            internalChange=true; try { dates[index].Text=text; } finally { internalChange=false; }
        }
        private void DateChanged(int index) {
            if (!ready || internalChange) return;
            if (index==0) { yearEdited=true; SetYearPrefix(false); }
            if (!dates[index].Focused || index==2) return;
            int value,min=index==0?1601:1,max=index==0?9999:12;
            if (dates[index].TextLength==dates[index].MaxLength && DateRules.TryNumber(dates[index].Text,min,max,out value)) FocusField(index+1);
        }
        private void TimeChanged(int index) {
            if (!ready || internalChange || !multi || IndividualView) return;
            DateTime first=items[0].Current.Local;
            int old=index==0?first.Hour:index==1?first.Minute:first.Second,value;
            if (!times[index].TryRead(out value) || value!=old) common.Checked=true;
        }
        public bool PreFilterMessage(ref Message m) {
            if (m.Msg!=0x0100 || !ContainsFocus || applying) return false;
            Keys key=(Keys)(int)m.WParam;
            if (key==Keys.Escape) { Close(); return true; }
            if ((Control.ModifierKeys & (Keys.Control|Keys.Alt))!=0) return false;
            int current=-1;
            for (int i=0;i<fields.Length;i++) if (fields[i].ContainsFocus) { current=i; break; }
            if (current<0) return false;
            if (key!=Keys.Left && key!=Keys.Right && key!=Keys.Up && key!=Keys.Down && key!=Keys.Tab && key!=Keys.Enter) return false;
            int target=Navigation.Target(current,key,(Control.ModifierKeys & Keys.Shift)!=0);
            if (target==Navigation.Apply) { if (dates[2].TextLength>0) Apply(); return true; }
            if (current<3 && target!=Navigation.None) NormalizeDate(current);
            if (current>=3 && target!=Navigation.None) times[current-3].Normalize();
            if (target>=0) FocusField(target);
            else if (target==Navigation.NextControl) { if (multi) { if (common.Visible) common.Focus(); else individual.Focus(); } else ok.Focus(); }
            else if (target==Navigation.PreviousControl) cancel.Focus();
            return true;
        }
        private void Invalid(string message,int field) {
            HideSelectionPopup(); MessageBox.Show(this,message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); FocusField(field);
        }
        private void SaveDraft() {
            if (sequence.IsConfirmed(sequence.Current)) return; // a confirmed item's revisit shows actual saved values
            string[] date=new string[3],time=new string[3];
            for (int i=0;i<3;i++) { date[i]=dates[i].Text; time[i]=times[i].Text; }
            drafts[sequence.Current]=new Draft(date,time,yearEdited);
        }
        private void LoadCurrent() {
            HideSelectionPopup(); internalChange=true;
            try {
                SelectedEntry item=items[sequence.Current]; DateTime current=item.Current.Local;
                bool saved=sequence.IsConfirmed(sequence.Current); Draft draft;
                individual.Checked=true; common.Checked=false;
                dates[0].Text=(saved?current.Year:Preferences.LoadYear()).ToString("0000",CultureInfo.InvariantCulture);
                dates[1].Text=saved?current.Month.ToString("00",CultureInfo.InvariantCulture):"";
                dates[2].Text=saved?current.Day.ToString("00",CultureInfo.InvariantCulture):"";
                for (int i=0;i<3;i++) times[i].ResetValue(i==0?current.Hour:i==1?current.Minute:current.Second);
                yearEdited=false;
                if (!saved && drafts.TryGetValue(sequence.Current,out draft)) {
                    for (int i=0;i<3;i++) { dates[i].Text=draft.Date[i]; times[i].RestoreDraft(draft.Time[i]); }
                    yearEdited=draft.YearEdited;
                }
                RenderHeader();
            } finally { internalChange=false; }
            FocusField(0);
        }
        private void GoPrevious() {
            if (applying || !sequence.Active || sequence.Current==0) return;
            SaveDraft(); if (sequence.Previous()) LoadCurrent();
        }
        private sealed class Input {
            internal int Year,Month,Day,Hour,Minute,Second;
            internal bool Preserve;
        }
        private Input ReadInput(bool preserve) {
            Input value=new Input(); value.Preserve=preserve;
            if (dates[0].TextLength!=4 || !DateRules.TryNumber(dates[0].Text,1601,9999,out value.Year)) { Invalid("올바른 연도를 입력하세요 (1601~9999).",0); return null; }
            if (!DateRules.TryNumber(dates[1].Text,1,12,out value.Month)) { Invalid("올바른 월을 입력하세요 (1~12).",1); return null; }
            if (!DateRules.TryNumber(dates[2].Text,1,DateTime.DaysInMonth(value.Year,value.Month),out value.Day)) { Invalid("올바른 일을 입력하세요.",2); return null; }
            if (!preserve) {
                if (!times[0].TryRead(out value.Hour)) { Invalid("올바른 시각을 입력하세요. (0~23)",3); return null; }
                if (!times[1].TryRead(out value.Minute)) { Invalid("올바른 시각을 입력하세요. (0~59)",4); return null; }
                if (!times[2].TryRead(out value.Second)) { Invalid("올바른 시각을 입력하세요. (0~59)",5); return null; }
            }
            NormalizeDate(1); NormalizeDate(2); return value;
        }
        private bool WriteSelection(List<int> indices,Input input,out int successes) {
            successes=0; long[] targets=new long[indices.Count];
            for (int i=0;i<indices.Count;i++) {
                SelectedEntry item=items[indices[i]];
                try { targets[i]=DateRules.Compose(input.Year,input.Month,input.Day,input.Hour,input.Minute,input.Second,item.Current,input.Preserve); }
                catch (Exception ex) { Invalid(item.Path+"\r\n\r\n"+ex.Message,2); return false; }
            }
            applying=true; UseWaitCursor=true; ok.Enabled=false; cancel.Enabled=false; previous.Enabled=false;
            List<string> errors=new List<string>();
            try {
                for (int i=0;i<indices.Count;i++) {
                    int index=indices[i]; SelectedEntry item=items[index];
                    try {
                        NativeFile.Write(item.Path,kind,targets[i]);
                        sequence.Confirm(index); drafts.Remove(index); successes++;
                        item.RecordWrite(targets[i]); NativeFile.Notify(item.Path);
                    } catch (Exception ex) { errors.Add(item.Path+"\r\n"+ex.Message); }
                }
                if (successes>0) {
                    try { Preferences.SaveYear(input.Year); }
                    catch (Exception ex) { MessageBox.Show(this,"LastYear could not be saved.\r\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                }
            } finally { applying=false; UseWaitCursor=false; ok.Enabled=true; cancel.Enabled=true; previous.Enabled=sequence.Active && sequence.Current>0; }
            if (errors.Count==0) return true;
            string summary=String.Format(CultureInfo.InvariantCulture,"완료: {0}개 / 실패: {1}개",successes,errors.Count);
            using (ErrorForm report=new ErrorForm(summary,errors)) report.ShowDialog(this);
            return false;
        }
        internal void VerifyWorkflowForTest() {
            if (!multi || items.Count!=2) throw new Exception("Expected two test items.");
            if (individual.Checked || previous.Enabled || !header.Text.StartsWith("총 ")) throw new Exception("Initial bulk mode.");
            if (yearOriginal.Text.IndexOf(items[0].Original.Local.Year.ToString(CultureInfo.InvariantCulture),StringComparison.Ordinal)<0) throw new Exception("Original year annotation.");
            dates[0].Text="202"; // simulate first deletion from the default year
            if (dates[0].Text!="202" || !yearEdited || dates[0].Left!=2) throw new Exception("Numeric year input and prefix removal.");
            individual.Checked=true; sequence.Start();
            SelectedEntry first=items[0]; DateTime original=first.Original.Local;
            long value=DateRules.Compose(2024,2,29,12,34,56,first.Current,false);
            NativeFile.Write(first.Path,kind,value); first.RecordWrite(value); sequence.Confirm(0);
            if (!sequence.Next()) throw new Exception("Advance to second item.");
            LoadCurrent();
            if (!previous.Enabled || !individual.Checked || dates[1].Text!="" || dates[2].Text!="") throw new Exception("Second item controls.");
            dates[1].Text="03"; dates[2].Text="15"; GoPrevious();
            if (sequence.Current!=0 || dates[0].Text!="2024" || dates[1].Text!="02" || dates[2].Text!="29") throw new Exception("Previous saved date.");
            if (dateLabel.Text.IndexOf(original.ToString("yyyy - MM - dd",CultureInfo.InvariantCulture),StringComparison.Ordinal)<0 ||
                timeLabel.Text.IndexOf(original.ToString("HH : mm : ss",CultureInfo.InvariantCulture),StringComparison.Ordinal)<0) throw new Exception("Original labels.");
            if (times[0].Text!="12" || times[1].Text!="34" || times[2].Text!="56") throw new Exception("Previous saved time.");
            List<int> pending=sequence.Pending();
            if (pending.Count!=1 || pending[0]!=1) throw new Exception("Confirmed entry excluded from remaining selection.");
            using (SelectionGrid grid=new SelectionGrid(items)) {
                if (grid.Columns.Count!=4 || grid.Items.Count!=2 || grid.Items[0].Text!=first.Name) throw new Exception("Metadata table.");
            }
            using (RemainingForm warning=new RemainingForm(first,new List<SelectedEntry>{items[1]})) {
                if (warning.Choice!=RemainingChoice.ContinueIndividual) throw new Exception("Warning must default to continue individually.");
            }
            if (!sequence.Next()) throw new Exception("Return to second item.");
            LoadCurrent();
            if (dates[1].Text!="03" || dates[2].Text!="15") throw new Exception("Unconfirmed draft restored.");
        }
        private void Apply() {
            if (applying) return;
            HideSelectionPopup(); bool editOne=!multi || sequence.Active || individual.Checked;
            Input input=ReadInput(multi && !editOne && !common.Checked); if (input==null) return;
            int written;
            if (!multi || !editOne) {
                bool complete=WriteSelection(sequence.Pending(),input,out written);
                if (complete) { Close(); return; }
                if (multi && written>0) { sequence.Start(); LoadCurrent(); }
                return;
            }
            bool stopIndividual=sequence.Active && !individual.Checked;
            if (!sequence.Active) sequence.Start();
            int index=sequence.Current;
            if (!WriteSelection(new List<int>{index},input,out written)) { RenderHeader(); return; }
            // The current item is now saved. Only still-unconfirmed entries are offered for bulk change.
            List<int> pending=sequence.Pending();
            if (stopIndividual && pending.Count>0) {
                List<SelectedEntry> remaining=new List<SelectedEntry>(); foreach (int i in pending) remaining.Add(items[i]);
                RemainingChoice choice;
                using (RemainingForm warning=new RemainingForm(items[index],remaining)) { warning.ShowDialog(this); choice=warning.Choice; }
                if (choice!=RemainingChoice.ContinueIndividual) {
                    DateTime saved=items[index].Current.Local;
                    Input bulk=new Input { Year=saved.Year,Month=saved.Month,Day=saved.Day,Hour=saved.Hour,Minute=saved.Minute,Second=saved.Second,Preserve=choice==RemainingChoice.DateOnly };
                    if (WriteSelection(pending,bulk,out written)) { Close(); return; }
                    if (sequence.GoToPending()) LoadCurrent(); else Close();
                    return;
                }
            }
            if (stopIndividual && pending.Count==0) { Close(); return; }
            if (sequence.Next()) LoadCurrent(); else Close();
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
