using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace Reclaim {
    sealed class Desktop : Form {
        readonly Color ink = Color.FromArgb(22,42,63), teal = Color.FromArgb(0,110,105);
        readonly Color paper = Color.FromArgb(242,246,249);
        readonly ComboBox drives = new ComboBox(), modes = new ComboBox(), sizes = new ComboBox();
        readonly Label location = new Label(), status = new Label(), selected = new Label();
        readonly TextBox query = new TextBox(), preview = new TextBox();
        readonly ListView results = new ListView();
        readonly ProgressBar bar = new ProgressBar();
        readonly string home = AppDomain.CurrentDomain.BaseDirectory;
        Button start, stop, save, browse, demo, choose, mark;
        List<Candidate> rows = new List<Candidate>();
        Source source;
        CancellationTokenSource cancel;
        bool refreshing;
        string path;
        bool raw;

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args) {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var window=new Desktop();
            if(args.Length==2 && args[0]=="--test-image") {
                // Test only an image. Never select or open a live device here.
                window.Shown+=async delegate {
                    Environment.ExitCode=1;
                    window.SetSource(args[1],false);
                    await window.Scan(0);
                    if(window.results.Items.Count==2) {
                        window.results.Items[0].Selected=true;
                        window.results.Items[0].Checked=true;
                        window.Preview();
                        if(window.preview.Text.StartsWith("You recovered") && window.save.Enabled)
                            Environment.ExitCode=0;
                    }
                    window.Close();
                };
            }
            Application.Run(window);
        }

        T Put<T>(T c, int x, int y, int w, int h) where T : Control {
            c.SetBounds(x,y,w,h);
            Controls.Add(c);
            return c;
        }
        Label Caption(string t, int x, int y, int w) {
            return Put(new Label { Text=t, ForeColor=ink, Font=new Font("Segoe UI",9,FontStyle.Bold) },x,y,w,22);
        }
        Button ActionButton(string title, int x, int y, int width, bool primary, EventHandler click) {
            var b = Put(new Button {Text=title, FlatStyle=FlatStyle.Flat, BackColor=primary ? teal : Color.White,
                ForeColor=primary ? Color.White : ink, Cursor=Cursors.Hand},x,y,width,34);
            b.FlatAppearance.BorderColor=primary ? teal : Color.FromArgb(201,214,222);
            b.Click += click;
            return b;
        }

        Desktop() {
            Text = "Reclaim   |   File recovery";
            Font = new Font("Segoe UI",10);
            ForeColor=ink; BackColor=paper;
            AutoScaleMode=AutoScaleMode.Dpi;
            AutoScaleDimensions=new SizeF(96,96);
            StartPosition=FormStartPosition.CenterScreen;
            ClientSize=new Size(1000,650);
            MinimumSize=Size;
            AutoScroll=true;
            Shown+=delegate {
                var area=Screen.FromControl(this).WorkingArea;
                if(Width>area.Width || Height>area.Height) {
                    MinimumSize=Size.Empty;
                    Bounds=area;
                }
            };
            var title=Put(new Label {Text="   Reclaim",Font=new Font("Segoe UI",21,FontStyle.Bold),
                BackColor=ink,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft},0,0,1000,66);
            title.Anchor |= AnchorStyles.Right;
            var badge=Put(new Label {Text="READ-ONLY SCAN     /     0.1.1   PREVIEW",BackColor=ink,
                ForeColor=Color.FromArgb(128,228,211),Font=new Font("Segoe UI",9,FontStyle.Bold),
                TextAlign=ContentAlignment.MiddleRight},694,20,280,26);
            badge.BringToFront(); badge.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            Caption("1    SOURCE",24,82,200);
            Caption("2    SCAN METHOD",530,82,240);
            Put(drives,24,110,94,32);
            drives.DropDownStyle=ComboBoxStyle.DropDownList;
            drives.DropDown += delegate { RefreshDrives(); };
            RefreshDrives();
            choose=ActionButton("Use drive",124,106,99,false,delegate {
                if (drives.SelectedItem!=null) SetSource(drives.Text,true);
            });
            browse=ActionButton("Open image",233,106,126,false,delegate {
                using(var dialog=new OpenFileDialog { Filter="Disk images|*.img;*.dd;*.raw;*.bin|All files|*.*" })
                    if (dialog.ShowDialog()==DialogResult.OK) SetSource(dialog.FileName,false);
            });
            demo=ActionButton("Try demo",369,106,110,false,delegate {
                string example=Path.Combine(home,"Demo.img");
                if(File.Exists(example)) SetSource(example,false);
                else status.Text="Demo.img is missing. Use Open image or get the demo package.";
            });
            Put(modes,530,110,200,34);
            modes.DropDownStyle=ComboBoxStyle.DropDownList;
            modes.Items.AddRange(new object[]{"Quick scan  /  NTFS","Deep scan  /  signatures","Find NTFS volumes"});
            modes.SelectedIndex=0;
            start=ActionButton("Start scan",741,106,127,true,async delegate {await Scan(0);});
            stop=ActionButton("Cancel",878,106,96,false,delegate {if(cancel!=null) cancel.Cancel();});
            Put(location,24,150,950,23);
            location.AutoEllipsis=true;
            location.Text="Open a disk image, try the included demo or choose a drive and click Use drive.";
            Put(bar,24,179,950,7).Anchor |= AnchorStyles.Right;
            Put(status,24,195,950,26).Anchor |= AnchorStyles.Right;
            status.Text="Live drives require administrator access. Save recovered files to a separate disk.";
            Caption("3    RESULTS",24,235,124);
            Put(query,151,231,205,30);
            query.AccessibleName="Filter by name, extension or date";
            Put(sizes,368,231,147,30);
            sizes.DropDownStyle=ComboBoxStyle.DropDownList;
            sizes.Items.AddRange(new object[]{"All sizes","Under 1 MB","1 to 100 MB","100 MB or more"});
            sizes.SelectedIndex=0;
            mark=ActionButton("Select visible",527,226,142,false,delegate {
                bool all=results.Items.Cast<ListViewItem>().All(x=>x.Checked);
                results.BeginUpdate();
                refreshing=true;
                foreach(ListViewItem x in results.Items) {
                    var c=(Candidate)x.Tag;
                    if(c.Volume<0) { c.Chosen=!all; x.Checked=!all; }
                }
                refreshing=false;
                results.EndUpdate();
                UpdateCount();
            });
            var label=Caption("DATA PREVIEW",693,235,260);
            label.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            Put(results,24,270,645,293);
            results.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom;
            results.View=View.Details; results.CheckBoxes=true; results.FullRowSelect=true;
            results.HideSelection=false; results.MultiSelect=false; results.BorderStyle=BorderStyle.FixedSingle;
            results.Columns.Add("Name",220); results.Columns.Add("Size",90);
            results.Columns.Add("Evidence",155); results.Columns.Add("Modified UTC",155);
            results.ItemCheck += delegate(object sender, ItemCheckEventArgs e) {
                if(refreshing) return;
                var c=(Candidate)results.Items[e.Index].Tag;
                if(c.Volume>=0) { e.NewValue=CheckState.Unchecked; return; }
                c.Chosen=e.NewValue==CheckState.Checked;
                UpdateCount();
            };
            results.SelectedIndexChanged += delegate {Preview();};
            results.DoubleClick += async delegate {
                if(cancel!=null || results.SelectedItems.Count==0) return;
                long offset=((Candidate)results.SelectedItems[0].Tag).Volume;
                if(offset>=0) {modes.SelectedIndex=0; await Scan(offset);}
            };
            Put(preview,693,270,281,293);
            preview.Multiline=true; preview.ReadOnly=true; preview.ScrollBars=ScrollBars.Vertical;
            preview.BackColor=Color.White; preview.BorderStyle=BorderStyle.FixedSingle;
            preview.Font=new Font("Consolas",9.5f);
            preview.Anchor=AnchorStyles.Right|AnchorStyles.Top|AnchorStyles.Bottom;
            preview.Text="Select a result to inspect its text or first bytes safely.";
            Put(selected,24,579,635,54);
            selected.Anchor=AnchorStyles.Bottom|AnchorStyles.Left;
            save=ActionButton("Recover selected",693,582,281,true,async delegate {await Export();});
            save.Anchor=AnchorStyles.Bottom|AnchorStyles.Right;
            query.TextChanged += delegate {Filter();};
            sizes.SelectedIndexChanged += delegate {Filter();};
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if(cancel!=null) {cancel.Cancel(); e.Cancel=true; status.Text="Stopping... Close again when idle."; }
                else if(source!=null) source.Dispose();
            };
            Busy(false);
            UpdateCount();
        }

        void RefreshDrives() {
            string previous=drives.Text;
            drives.Items.Clear();
            foreach(DriveInfo drive in DriveInfo.GetDrives()) {
                if(drive.DriveType==DriveType.Fixed || drive.DriveType==DriveType.Removable)
                    drives.Items.Add(drive.Name.Substring(0,2));
            }
            if(drives.Items.Count>0) drives.SelectedIndex=Math.Max(0,drives.Items.IndexOf(previous));
        }

        void SetSource(string target, bool isRaw) {
            if(source!=null) {source.Dispose(); source=null;}
            path=target; raw=isRaw;
            location.Text="Selected   /   " + path;
            status.Text=raw ? "Live volume selected. Use administrator access and a separate destination disk." :
                              "Image selected. Quick scan looks for deleted NTFS records.";
            modes.SelectedIndex=0;
            rows.Clear(); Filter(); bar.Value=0; start.Enabled=true;
        }

        static string Human(long n) {
            if(n<1024) return n+" B";
            if(n<1048576) return (n/1024.0).ToString("0.0")+" KB";
            if(n<1073741824) return (n/1048576.0).ToString("0.0")+" MB";
            return (n/1073741824.0).ToString("0.00")+" GB";
        }

        void Busy(bool on) {
            foreach(Control c in new Control[]{choose,browse,demo,drives,modes,query,sizes,results,mark})
                c.Enabled=!on;
            stop.Enabled=on;
            start.Enabled=!on && path!=null;
            UpdateCount();
        }

        void UpdateCount() {
            int count=0;
            long bytes=0;
            foreach(var r in rows) if(r.Chosen) {count++; bytes+=r.Size;}
            selected.Text=results.Items.Count+" visible   /   "+count+" selected   /   "+Human(bytes)+
                "\r\nFilter by name, extension or date. Hidden selections stay checked.";
            save.Enabled=cancel==null && count>0;
        }

        void Filter() {
            refreshing=true;
            results.BeginUpdate(); results.Items.Clear(); preview.Clear();
            foreach(var row in rows) {
                if((row.Name+" "+row.Modified).IndexOf(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)<0) continue;
                if(sizes.SelectedIndex==1 && row.Size>=1048576 || sizes.SelectedIndex==2 &&
                    (row.Size<1048576 || row.Size>=104857600) || sizes.SelectedIndex==3 && row.Size<104857600) continue;
                var item=new ListViewItem(new[]{row.Name,Human(row.Size),row.Evidence,row.Modified});
                item.Tag=row; item.Checked=row.Chosen;
                results.Items.Add(item);
            }
            results.EndUpdate(); refreshing=false;
            UpdateCount();
        }

        void Preview() {
            if(refreshing || cancel!=null || results.SelectedItems.Count==0) return;
            var c=(Candidate)results.SelectedItems[0].Tag;
            if(c.Volume>=0) {preview.Text="Possible NTFS boot sector.\r\nDouble-click this row to inspect its file table.";return;}
            try {
                using(var s=new MemoryStream()) {
                    c.Copy(source,s,4096,CancellationToken.None);
                    byte[] bytes=s.ToArray();
                    string sample=Encoding.UTF8.GetString(bytes);
                    if(sample.Any(ch=>ch=='\uFFFD'||(char.IsControl(ch) && "\t\r\n".IndexOf(ch)<0))) {
                        var hex=new StringBuilder("First bytes (hex)\r\n\r\n");
                        for(int i=0;i<Math.Min(512,bytes.Length);i+=8)
                            hex.AppendLine(BitConverter.ToString(bytes,i,Math.Min(8,bytes.Length-i)).Replace('-',' '));
                        sample=hex.ToString();
                    }
                    preview.Text=sample;
                }
            } catch(Exception error) {preview.Text=error.Message;}
        }

        async Task Scan(long offset) {
            if(cancel!=null || path==null) return;
            string mode=new[]{"quick","deep","volumes"}[modes.SelectedIndex];
            cancel=new CancellationTokenSource();
            Busy(true);
            rows.Clear(); query.Clear(); sizes.SelectedIndex=0; Filter(); bar.Value=0;
            status.Text="Opening read-only source...";
            try {
                if(source==null) source=new Source(path,raw);
                location.Text="Selected   /   "+path+"   /   "+Human(source.Size)+"   /   Start byte "+offset;
                string engine=Path.Combine(home,"Reclaim.Engine.exe");
                var token=cancel.Token;
                rows=await Task.Run(()=>Scanner.Run(source,engine,mode,offset,(pct,count)=>
                    BeginInvoke((Action)delegate {
                        bar.Value=pct;
                        status.Text="Scanning   /   "+pct+"%   /   "+count+" candidates";
                    }),token));
                Filter();
                bar.Value=100;
                status.Text=rows.Count+" candidates. "+(mode=="volumes"?"Double-click a row to quick scan it.":
                    mode=="deep"?"Signatures may include active files and incomplete copies.":"Check files to recover. Contents may have changed.");
            } catch(Exception e) {
                status.Text=cancel.IsCancellationRequested?"Scan cancelled.":e.Message;
            } finally {cancel.Dispose(); cancel=null; Busy(false);}
        }

        string BrowseDestination(List<string> disks) {
            using(var dialog=new FolderBrowserDialog { ShowNewFolderButton=false }) {
                if(source.Raw) {
                    dialog.Description="Scanning " + source.PathName + "   /   Choose a folder on a separate disk.\r\n" +
                        "Other drives detected: " + string.Join(", ", disks);
                    dialog.SelectedPath=disks[0];
                } else {
                    dialog.Description="Choose an existing folder for the recovered copies.";
                }
                return dialog.ShowDialog(this)==DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        bool RetryDestination(string reason) {
            status.Text="Nothing saved. Your scan results and checked files are still available.";
            return MessageBox.Show(this, reason+"\r\n\r\nYour selection will be kept.",
                "Choose another destination", MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning)==DialogResult.Retry;
        }

        async Task Export() {
            var chosen=rows.Where(x=>x.Chosen).ToList();
            if(chosen.Count==0 || cancel!=null) return;
            string folder;
            string amount=chosen.Count==1 ? "1 file" : chosen.Count+" files";
            try {
                folder=Destination.Choose(source, BrowseDestination, RetryDestination, target=>
                    MessageBox.Show(this,"Save "+amount+" to this folder?\r\n"+target+
                    "\r\n\r\nSelections hidden by filters are included. Inspect recovered files before opening.",
                    "Recover copies",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK);
            } catch(Exception e) {
                status.Text="No files saved. Choose a different folder and try again.";
                MessageBox.Show(this,e.Message,"Could not verify the destination",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return;
            }
            if(folder==null) {
                status.Text="No files saved. Your selection is still checked.";
                return;
            }
            cancel=new CancellationTokenSource(); Busy(true); bar.Value=0;
            int count=0;
            string last=null;
            try {
                foreach(var file in chosen) {
                    status.Text="Recovering "+(count+1)+" of "+chosen.Count;
                    last=await Task.Run(()=>file.Export(source,folder,cancel.Token));
                    count++; bar.Value=count*100/chosen.Count;
                }
                string locationText=count==1 ? last : folder;
                status.Text="Saved "+amount+"   /   "+locationText;
                MessageBox.Show(this,"Saved "+amount+".\r\n\r\n"+locationText+
                    "\r\n\r\nCheck the contents before using recovered files.",
                    "Recovery complete",MessageBoxButtons.OK,MessageBoxIcon.Information);
            } catch(Exception e) {
                string message=count==0 ? "No files saved." : "Saved "+count+" of "+chosen.Count+" in "+folder+".";
                status.Text=message+" "+(cancel.IsCancellationRequested?"Cancelled.":e.Message);
                if(!cancel.IsCancellationRequested)
                    MessageBox.Show(this,message+"\r\n\r\n"+e.Message+"\r\n\r\nCheck the destination and retry. Your scan is still open.",
                        "Recovery stopped",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            } finally {cancel.Dispose(); cancel=null; Busy(false);}
        }
    }
}
