using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Folio {
    internal sealed partial class Workspace {
        readonly Window window;
        readonly FlowDocumentScrollViewer reader;
        readonly TextBox source;
        readonly TreeView files;
        readonly DispatcherTimer statusTimer;
        readonly Settings settings=new Settings(Settings.DefaultPath());
        readonly List<TreeViewItem> fileItems = new List<TreeViewItem>();
        readonly string[] sampleIds = {"welcome","syntax","keys"};
        readonly string[] sampleTitles = {"Знакомство.md","Синтаксис.md","Клавиши.md"};
        DocumentFile doc;
        MarkdownPage page;
        string folder;
        int mode;
        double fontSize=17, column=760;
        bool serif=true, changing=false, selecting=false;
        const string Filter="Markdown (*.md, *.markdown, *.mdown, *.mkd, *.mkdn)|*.md;*.markdown;*.mdown;*.mkd;*.mkdn|Все файлы (*.*)|*.*";
        T Get<T>(string id) where T:class { return (T)window.FindName(id); }
        void Button(string id,string icon,string label,Action action) {
            var b=Get<Button>(id); b.Content=Symbols.Label(icon,label); b.Click+=delegate { Guard(action); };
            System.Windows.Automation.AutomationProperties.SetName(b,label ?? (b.ToolTip as string) ?? id);
        }
        void Guard(Action action) {
            try { action(); } catch(Exception ex) {
                if (ex is OutOfMemoryException) throw;
                MessageBox.Show(window,ex.GetBaseException().Message,"Folio",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
        internal Workspace(Window window,string[] args,Instance instance) {
            this.window=window; this.instance=instance; reader=Get<FlowDocumentScrollViewer>("Reader"); source=Get<TextBox>("Source"); files=Get<TreeView>("Files");
            var screen=SystemParameters.WorkArea;
            window.Width=Math.Min(window.Width,screen.Width); window.Height=Math.Min(window.Height,screen.Height);
            using (var s=Program.Asset("folio.ico")) window.Icon=BitmapFrame.Create(s,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            Button("OpenFile","file","Открыть файл",OpenDialog);
            Button("OpenFolder","folder","Открыть папку",FolderDialog);
            Button("Guide","help","Справочник",delegate { LoadSample(0); });
            Button("RailNew","plus","Новый документ",New);
            Button("Collapse","collapse",null,ToggleSidebar);
            Button("ToggleSide","panel",null,ToggleSidebar);
            Button("ThemeSwitch","theme",null,SwitchTheme);
            Button("ThemeCustom","palette",null,CustomColors);
            // Two signs in one icon need a little more room than the others.
            Get<Button>("ThemeSwitch").Content=Symbols.Label("theme",null,21); Get<Button>("ThemeCustom").Content=Symbols.Label("palette",null,18);
            Button("Print","print","Печать",Print);
            Button("More","more",null,More);
            Button("ReadMode","book","Чтение",delegate { SetMode(0); });
            Button("EditMode","edit","Правка",delegate { SetMode(1); });
            Button("CodeMode","code","Код",delegate { SetMode(2); });
            Button("Outline","outline",null,Outline);
            Button("Save","save","Сохранить",delegate { Save(false); });
            Get<Button>("ViewOptions").Click+=delegate { Guard(Options); };
            Get<Button>("NewFile").Click+=delegate { Guard(New); };
            Get<Button>("AddParagraph").Click+=delegate { Guard(AddParagraph); };
            Get<Button>("FindNext").Click+=delegate { Guard(delegate { FindNext(false); }); };
            Get<Button>("CloseFind").Click+=delegate { Guard(CloseFind); };
            Get<TextBox>("Query").KeyDown+=delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Enter) { e.Handled=true; Guard(delegate { FindNext((Keyboard.Modifiers&ModifierKeys.Shift)!=0); }); }
                if (e.Key==Key.Escape) { e.Handled=true; Guard(CloseFind); }
            };
            files.SelectedItemChanged+=delegate(object sender,RoutedPropertyChangedEventArgs<object> e) {
                if (selecting) return;
                var item=e.NewValue as TreeViewItem;
                if (item==null || item.Tag==null) return;
                string id=(string)item.Tag;
                if (Directory.Exists(id)) { item.IsExpanded=true; return; }
                Guard(delegate {
                    if (id.StartsWith("sample:")) LoadSample(Array.IndexOf(sampleIds,id.Substring(7)));
                    else OpenPath(id,false);
                });
                SelectCurrent();
            };
            statusTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(175) };
            statusTimer.Tick+=delegate { statusTimer.Stop(); Status(); };
            source.TextChanged+=delegate {
                if (changing || mode!=2) return;
                doc.Text=DocumentFile.Normalize(source.Text); inlineUndo.Clear(); QueueStatus();
            };
            window.PreviewKeyDown+=Keys;
            window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
                try { e.Cancel=!leaving && !CanLeave(); } catch(Exception ex) { e.Cancel=true; Guard(delegate { throw ex; }); }
            };
            window.PreviewDragOver+=delegate(object s,DragEventArgs e) {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects=DragDropEffects.Copy; e.Handled=true; }
            };
            window.PreviewDrop+=delegate(object s,DragEventArgs e) {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Handled=true; var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths!=null && paths.Length>0) Guard(delegate { OpenArgument(paths[0]); });
            };
            Get<Grid>("PageArea").SizeChanged+=delegate { PageWidth(); };
            double speed;
            if (Double.TryParse(settings.Get("scroll","1.75"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out speed)) scrollSpeed=speed>1.2 ? 1.75 : 1;
            Get<Grid>("PageArea").PreviewMouseWheel+=delegate(object s,MouseWheelEventArgs e) {
                if (Get<Border>("SourceSearch").IsMouseOver) return;
                if (Keyboard.Modifiers==ModifierKeys.Control) { e.Handled=true; StepZoom(e.Delta>0 ? 1 : -1); return; }
                WheelScroll(mode==2 ? TextScroll(source) : Scroll(),e);
            };
            files.PreviewMouseWheel+=delegate(object s,MouseWheelEventArgs e) { WheelScroll(TextScroll(files),e); };
            SetRail(settings.Get("sidebar","full")=="icons");
            LoadColors();
            zoomRender=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(90) };
            zoomRender.Tick+=delegate { Guard(ApplyZoom); };
            zoomTimer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(3) };
            zoomTimer.Tick+=delegate { if (Get<Border>("ZoomBadge").IsMouseOver) return; zoomTimer.Stop(); HideZoomBadge(); };
            Get<Border>("ZoomBadge").MouseLeave+=delegate { zoomTimer.Stop(); zoomTimer.Start(); };
            Get<Button>("ZoomInBadge").Click+=delegate { StepZoom(1); };
            Get<Button>("ZoomOutBadge").Click+=delegate { StepZoom(-1); };
            Get<Button>("ZoomReset").Click+=delegate { SetZoom(100); };
            window.Loaded+=delegate {
                LoadSample(0);
                if (args.Length>0) Guard(delegate { OpenArgument(args[0]); });
                instance.Listen(delegate(string[] paths) { window.Dispatcher.BeginInvoke(new Action(delegate { Receive(paths); })); });
                StartUpdates();
            };
        }
        void Keys(object sender,KeyEventArgs e) {
            var ctrl=(Keyboard.Modifiers & ModifierKeys.Control)!=0;
            var shift=(Keyboard.Modifiers & ModifierKeys.Shift)!=0;
            Action action=null;
            if (e.Key==Key.F9) action=ToggleSidebar;
            else if (e.Key==Key.F3 && !ctrl) action=delegate { FindNext(shift); };
            else if (e.Key==Key.Escape && editor!=null) {
                // Esc in the field's open menu only closes the menu.
                if (editor.ContextMenu!=null && editor.ContextMenu.IsOpen) return;
                action=delegate { EndEdit(false,true); };
            }
            else if (ctrl) {
                switch(e.Key) {
                    case Key.O: action=shift ? (Action)FolderDialog : OpenDialog; break;
                    case Key.N: action=New; break;
                    case Key.S: action=delegate { Save(shift); }; break;
                    case Key.P: action=Print; break;
                    case Key.F: action=Find; break;
                    case Key.D1: action=delegate { SetMode(0); }; break;
                    case Key.D2: action=delegate { SetMode(1); }; break;
                    case Key.D3: action=delegate { SetMode(2); }; break;
                    case Key.Enter: if (editor!=null) action=delegate { EndEdit(true,true); }; break;
                    case Key.Z: if (editor==null && mode!=2 && inlineUndo.Count>0) action=UndoInline; break;
                    case Key.OemPlus: case Key.Add: action=delegate { StepZoom(1); }; break;
                    case Key.OemMinus: case Key.Subtract: action=delegate { StepZoom(-1); }; break;
                    case Key.D0: case Key.NumPad0: action=delegate { SetZoom(100); }; break;
                }
            }
            if (action!=null) { e.Handled=true; Guard(action); }
        }
        void OpenArgument(string path) {
            if (Directory.Exists(path)) OpenDirectory(path);
            else OpenPath(path,true);
        }
        void New() {
            if (!CanLeave()) return;
            SwitchDocument(new DocumentFile("Без названия.md",""),2); SelectCurrent();
        }
        void OpenDialog() {
            var d=new OpenFileDialog { Filter=Filter,Title="Открыть Markdown",CheckFileExists=true };
            if (folder!=null) d.InitialDirectory=folder;
            if (d.ShowDialog(window)==true) OpenPath(d.FileName,true);
        }
        void FolderDialog() {
            string path=FolderPicker.Show(window,"Открыть папку с Markdown-документами",folder);
            if (path!=null) OpenDirectory(path);
        }
        void OpenPath(string path,bool library) {
            path=Path.GetFullPath(path);
            if (doc!=null && string.Equals(path,doc.PathName,StringComparison.OrdinalIgnoreCase)) return;
            var next=DocumentFile.Open(path);
            if (!CanLeave()) return;
            // A save during the prompt can target the very file being opened.
            if (!next.DiskUnchanged()) next=DocumentFile.Open(path);
            if (library) folder=Path.GetDirectoryName(path);
            SwitchDocument(next,0);
            if (library) BuildTree(); else SelectCurrent();
        }
        void OpenDirectory(string path) {
            if (!CanLeave()) return;
            var root=new DirectoryInfo(path);
            var first=root.GetFiles().Where(f=>DocumentFile.IsMarkdown(f.Name)).OrderBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).FirstOrDefault();
            var next=first==null ? new DocumentFile("Без названия.md","") : DocumentFile.Open(first.FullName);
            folder=root.FullName; SwitchDocument(next,first==null ? 2 : 0); BuildTree();
        }
        void LoadSample(int index) {
            if (index<0 || (doc!=null && doc.Sample==sampleIds[index])) return;
            if (!CanLeave()) return;
            folder=null;
            SwitchDocument(new DocumentFile(sampleTitles[index],Program.Text(sampleIds[index]+".md"),sampleIds[index]),0);
            BuildTree();
        }
        void SwitchDocument(DocumentFile next,int nextMode) {
            editor=null; inlineUndo.Clear(); doc=next; mode=nextMode;
            UpdateMode(false,true); Status();
        }
        bool CanLeave() {
            if (doc==null) return true;
            EndEdit(true,true);
            if (!doc.Dirty) return true;
            var answer=MessageBox.Show(window,"Сохранить изменения в «"+doc.Title+"»?","Folio",MessageBoxButton.YesNoCancel,MessageBoxImage.Question);
            if (answer==MessageBoxResult.Cancel) { if (mode!=2) Render(true); return false; }
            return answer==MessageBoxResult.No || Save(false);
        }
        bool Save(bool saveAs) {
            EndEdit(true,true);
            string path=doc.PathName;
            if (!saveAs && path!=null && !doc.Dirty) return true;
            if (path==null || saveAs) {
                var d=new SaveFileDialog { Filter=Filter,DefaultExt=".md",AddExtension=true,FileName=doc.Title,Title="Сохранить Markdown" };
                if (path!=null || folder!=null) d.InitialDirectory=path!=null ? Path.GetDirectoryName(path) : folder;
                if (d.ShowDialog(window)!=true) return false;
                path=d.FileName;
            }
            if (doc.PathName!=null && String.Equals(path,doc.PathName,StringComparison.OrdinalIgnoreCase) && !doc.DiskUnchanged()) {
                var answer=MessageBox.Show(window,"Файл на диске изменён или удалён. Записать текущую версию по этому пути?","Folio",MessageBoxButton.YesNo,MessageBoxImage.Question);
                if (answer!=MessageBoxResult.Yes) return false;
            }
            bool moved=!String.Equals(doc.PathName,path,StringComparison.OrdinalIgnoreCase);
            doc.Write(path);
            if (moved) { folder=Path.GetDirectoryName(doc.PathName); BuildTree(); if (mode!=2) Render(true); }
            Status(); return true;
        }
        void BuildTree() {
            selecting=true;
            try {
                files.Items.Clear(); fileItems.Clear();
                Get<TextBlock>("FolderLabel").Text=folder==null ? "Справочник Folio" : new DirectoryInfo(folder).Name;
                Get<TextBlock>("FolderLabel").ToolTip=folder;
                if (folder==null) {
                    for (int i=0;i<sampleIds.Length;i++) AddItem(files.Items,sampleTitles[i],"sample:"+sampleIds[i],false);
                } else Populate(files.Items,folder);
            } finally { selecting=false; }
            SelectCurrent();
        }
        void Populate(ItemCollection entries,string path) {
            try {
                var directory=new DirectoryInfo(path);
                foreach (var d in directory.GetDirectories().Where(d=>(d.Attributes & FileAttributes.Hidden)==0 && !MarkdownPage.IsLink(d.FullName)).OrderBy(d=>d.Name,StringComparer.CurrentCultureIgnoreCase))
                    AddItem(entries,d.Name,d.FullName,true);
                foreach (var f in directory.GetFiles().Where(f=>DocumentFile.IsMarkdown(f.Name)).OrderBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase))
                    AddItem(entries,f.Name,f.FullName,false);
                if (entries.Count==0) entries.Add(new TreeViewItem { Header="Нет Markdown-файлов",IsEnabled=false,FontStyle=FontStyles.Italic });
            } catch (UnauthorizedAccessException) { entries.Add(new TreeViewItem { Header="Нет доступа",IsEnabled=false }); }
              catch (IOException) { entries.Add(new TreeViewItem { Header="Папка недоступна",IsEnabled=false }); }
        }
        void AddItem(ItemCollection entries,string name,string id,bool directory) {
            var item=new TreeViewItem { Header=Symbols.Label(directory ? "folder" : "file",name,15),
                Tag=id,ToolTip=name,Cursor=Cursors.Hand,Margin=new Thickness(2,0,1,0) };
            System.Windows.Automation.AutomationProperties.SetName(item,name);
            entries.Add(item);
            if (directory) {
                item.Items.Add("…"); bool filled=false;
                item.Expanded+=delegate(object sender,RoutedEventArgs e) {
                    if (filled || e.OriginalSource!=item) return;
                    filled=true; item.Items.Clear(); Populate(item.Items,id);
                };
            } else fileItems.Add(item);
        }
        void SelectCurrent() {
            selecting=true;
            try {
                string tag=doc.Sample==null ? doc.PathName : "sample:"+doc.Sample;
                var item=fileItems.FirstOrDefault(i=>String.Equals(i.Tag as string,tag,StringComparison.OrdinalIgnoreCase));
                if (item!=null) item.IsSelected=true;
                else if (files.SelectedItem is TreeViewItem && !Directory.Exists(((TreeViewItem)files.SelectedItem).Tag as string))
                    ((TreeViewItem)files.SelectedItem).IsSelected=false;
            } finally { selecting=false; }
        }
        void SetMode(int value) { if (mode==value) return; EndEdit(true,false); mode=value; UpdateMode(true,value==2); }
        void UpdateMode(bool keepScroll,bool resetSource) {
            Get<Border>("SourceSearch").Visibility=Visibility.Collapsed;
            var ids=new[]{"ReadMode","EditMode","CodeMode"};
            for (int i=0;i<ids.Length;i++) {
                var b=Get<Button>(ids[i]); if (i==mode) b.SetResourceReference(Control.BackgroundProperty,"Surface"); else b.Background=Brushes.Transparent;
                if (i==mode) b.SetResourceReference(Control.BorderBrushProperty,"Rule"); else b.BorderBrush=Brushes.Transparent;
                b.FontWeight=i==mode ? FontWeights.SemiBold : FontWeights.Normal;
            }
            reader.Visibility=mode==2 ? Visibility.Collapsed : Visibility.Visible;
            source.Visibility=mode!=2 ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("EditTools").Visibility=mode==1 ? Visibility.Visible : Visibility.Collapsed;
            DefaultHint();
            if (mode==2) {
                if (resetSource) {
                    changing=true; source.IsUndoEnabled=false; source.Text=doc.Text.Replace("\n","\r\n"); source.IsUndoEnabled=true; changing=false;
                }
                source.Focus();
            } else Render(keepScroll);
            Status();
        }
        void DefaultHint() { Get<TextBlock>("EditHint").Text="Щёлкните по тексту, чтобы изменить его. Правая кнопка откроет разметку блока."; }
        void Status() {
            if (doc==null) return;
            bool modified=doc.Dirty || (editor!=null && DocumentFile.Normalize(editor.Text)!=initialEdit);
            window.Title=(modified ? "● " : "")+doc.Title+"  —  Folio";
            Get<Run>("Crumb").Text=folder==null ? (doc.Sample==null ? "Документы" : "Справочник") : new DirectoryInfo(folder).Name;
            Get<Run>("FileName").Text=doc.Title;
            Get<TextBlock>("State").Text=modified ? "Есть изменения" : doc.Sample!=null ? "Встроенный документ" : doc.PathName!=null ? "Сохранено" : "Новый документ";
            Get<System.Windows.Shapes.Ellipse>("StatusDot").SetResourceReference(System.Windows.Shapes.Shape.FillProperty,modified ? "Changed" : "Saved");
            int count=Regex.Matches(doc.Text,@"[\p{L}\p{N}]+(?:[-’'][\p{L}\p{N}]+)*").Count;
            Get<TextBlock>("Stats").Text=count.ToString("N0")+" "+Plural(count,"слово","слова","слов");
            Get<TextBlock>("FormatInfo").Text=doc.Encoding.WebName.ToUpperInvariant()+"   ·   "+(doc.Newline=="\n" ? "LF" : doc.Newline=="\r" ? "CR" : "CRLF")+"   ·   Markdown";
        }
        static string Plural(int n,string one,string few,string many) {
            if (n%100>=11 && n%100<=14) return many;
            return n%10==1 ? one : n%10>=2 && n%10<=4 ? few : many;
        }
        void QueueStatus() { statusTimer.Stop(); statusTimer.Start(); }
        bool rail;
        void ToggleSidebar() { SetRail(!rail); settings.Set("sidebar",rail ? "icons" : "full"); }
        // Collapsed, the library shrinks to a strip of icon buttons, as in many editors.
        void SetRail(bool value) {
            rail=value;
            var hidden=rail ? Visibility.Collapsed : Visibility.Visible;
            Get<ColumnDefinition>("SideWidth").Width=new GridLength(rail ? 64 : 236);
            Get<TextBlock>("BrandName").Visibility=hidden;
            Get<StackPanel>("LibraryHeader").Visibility=hidden;
            files.Visibility=hidden;
            Get<Button>("RailNew").Visibility=rail ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("Brand").Margin=rail ? new Thickness(12,28,13,27) : new Thickness(23,28,15,27);
            Get<StackPanel>("OpenButtons").Margin=rail ? new Thickness(10,0,10,23) : new Thickness(16,0,16,23);
            Get<StackPanel>("Footer").Margin=rail ? new Thickness(10,0,10,17) : new Thickness(16,0,16,17);
            foreach (var entry in new[]{ new[]{"OpenFile","file","Открыть файл"}, new[]{"OpenFolder","folder","Открыть папку"}, new[]{"Guide","help","Справочник"}, new[]{"RailNew","plus",null} }) {
                var b=Get<Button>(entry[0]);
                b.Content=Symbols.Label(entry[1],rail ? null : entry[2]);
                b.HorizontalContentAlignment=rail ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            }
            var collapse=Get<Button>("Collapse");
            collapse.Content=Symbols.Label(rail ? "expand" : "collapse",null);
            collapse.ToolTip=rail ? "Развернуть панель (F9)" : "Свернуть панель (F9)";
            collapse.Margin=rail ? new Thickness(0,6,0,0) : new Thickness(4,0,0,0);
            collapse.HorizontalContentAlignment=HorizontalAlignment.Center;
            DockPanel.SetDock(collapse,rail ? Dock.Bottom : Dock.Right);
            Get<Button>("ToggleSide").ToolTip=rail ? "Развернуть библиотеку (F9)" : "Свернуть библиотеку (F9)";
        }
        void PageWidth() {
            double width=Get<Grid>("PageArea").ActualWidth;
            var save=Get<Button>("Save"); bool compact=width<680;
            if (!Equals(save.Tag,compact)) { save.Tag=compact; save.Content=Symbols.Label("save",compact ? null : "Сохранить"); }
            if (page==null) return;
            // The column grows with the zoom; only the side margins shrink.
            double pad=Math.Max(width<650 ? 24 : 38,(width-column*zoom/100.0)/2);
            page.Document.PagePadding=new Thickness(pad,30,pad,48);
        }
        void Render(bool keepScroll) {
            var scroll=Scroll(); double offset=keepScroll && scroll!=null ? scroll.VerticalOffset : 0;
            var next=new MarkdownPage(doc,fontSize*zoom/100.0,serif,false,ResolveWiki,zoom/100.0);
            next.Editing=mode==1;
            next.EditRun=StartRun; next.EditBlock=StartBlock; next.OpenLink=OpenLink;
            page=next; reader.Document=next.Document; PageWidth();
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate {
                if (page!=next) return; var s=Scroll(); if (s!=null) s.ScrollToVerticalOffset(offset);
            }));
        }
        // Mouse wheel step: Windows' "lines per notch" × 16 px, multiplied by the
        // speed chosen in the ⋯ menu (WPF's own step felt slow on long documents).
        double scrollSpeed=1.75;
        static readonly double[] ScrollSpeeds={1,1.75};
        static readonly string[] ScrollNames={"Стандартная","Быстрая"};
        void WheelScroll(ScrollViewer scroll,MouseWheelEventArgs e) {
            if (scroll==null || Keyboard.Modifiers!=ModifierKeys.None) return;
            int lines=SystemParameters.WheelScrollLines;
            double step=lines<0 ? scroll.ViewportHeight : 16.0*Math.Max(1,lines)*scrollSpeed;
            scroll.ScrollToVerticalOffset(Math.Max(0,Math.Min(scroll.ScrollableHeight,scroll.VerticalOffset-e.Delta/120.0*step)));
            e.Handled=true;
        }
        static ScrollViewer TextScroll(Control control) {
            control.ApplyTemplate();
            var found=control.Template==null ? null : control.Template.FindName("PART_ContentHost",control) as ScrollViewer;
            if (found!=null) return found;
            return FindChild<ScrollViewer>(control);
        }
        static T FindChild<T>(DependencyObject parent) where T:DependencyObject {
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
                var child=VisualTreeHelper.GetChild(parent,i);
                var match=child as T ?? FindChild<T>(child); if (match!=null) return match;
            }
            return null;
        }
        void SetScrollSpeed(double value) {
            scrollSpeed=value; settings.Set("scroll",value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        ScrollViewer Scroll() { reader.ApplyTemplate(); return reader.Template.FindName("PART_ContentHost",reader) as ScrollViewer; }
        void Print() {
            EndEdit(true,true);
            var snapshot=doc; bool bookFont=serif;
            PrintPreview.Show(window,doc.Title,delegate(Size paper) {
                var print=new MarkdownPage(snapshot,14,bookFont,true,ResolveWiki);
                print.Document.PagePadding=new Thickness(42); print.Document.PageWidth=paper.Width; print.Document.PageHeight=paper.Height;
                return print.Document;
            });
        }
        void Find() {
            EndEdit(true,true);
            var query=Get<TextBox>("Query");
            string selected=mode==2 ? source.SelectedText : reader.Selection!=null ? reader.Selection.Text : "";
            if (!String.IsNullOrEmpty(selected) && selected.Length<200 && selected.IndexOfAny(new[]{'\r','\n'})<0) query.Text=selected;
            readerMatch=-1;
            Get<Border>("SourceSearch").Visibility=Visibility.Visible;
            Get<Button>("FindNext").Content="Далее"; query.Focus(); query.SelectAll();
        }
        void FindNext(bool backwards) {
            if (Get<Border>("SourceSearch").Visibility!=Visibility.Visible) { Find(); return; }
            if (mode==2) FindSource(backwards); else FindReader(backwards);
        }
        int readerMatch=-1;
        // Searches the rendered page, so matches follow what the reader sees,
        // including words split by bold or links.
        void FindReader(bool backwards) {
            string query=Get<TextBox>("Query").Text;
            if (query.Length==0 || page==null) return;
            var text=new System.Text.StringBuilder();
            var starts=new List<TextPointer>(); var offsets=new List<int>();
            var end=page.Document.ContentEnd;
            for (var p=page.Document.ContentStart; p!=null && p.CompareTo(end)<0; p=p.GetNextContextPosition(LogicalDirection.Forward)) {
                var context=p.GetPointerContext(LogicalDirection.Forward);
                if (context==TextPointerContext.Text) { starts.Add(p); offsets.Add(text.Length); text.Append(p.GetTextInRun(LogicalDirection.Forward)); }
                else if (context==TextPointerContext.ElementStart) {
                    var element=p.GetAdjacentElement(LogicalDirection.Forward);
                    if (element is System.Windows.Documents.Block || element is LineBreak || element is TableCell) text.Append('\n');
                }
            }
            string all=text.ToString();
            const StringComparison cmp=StringComparison.CurrentCultureIgnoreCase;
            int index;
            if (backwards) {
                index=readerMatch>0 ? all.LastIndexOf(query,Math.Min(all.Length-1,readerMatch+query.Length-2),cmp) : -1;
                if (index<0) index=all.LastIndexOf(query,cmp);
            } else {
                index=readerMatch>=0 && readerMatch+1<all.Length ? all.IndexOf(query,readerMatch+1,cmp) : -1;
                if (index<0) index=all.IndexOf(query,cmp);
            }
            if (index<0) { readerMatch=-1; Get<Button>("FindNext").Content="Не найдено"; return; }
            readerMatch=index; Get<Button>("FindNext").Content="Далее";
            Func<int,bool,TextPointer> at=delegate(int offset,bool after) {
                int i=offsets.Count-1; while (i>0 && offsets[i]>offset) i--;
                return starts[i].GetPositionAtOffset(offset-offsets[i]+(after ? 1 : 0));
            };
            var first=at(index,false); var last=at(index+query.Length-1,true);
            if (first==null || last==null) return;
            reader.Selection.Select(first,last);
            // WPF draws a viewer's selection only after the viewer has had focus once;
            // pass focus through it and return to the search box for the next Enter.
            var box=Get<TextBox>("Query"); bool typing=box.IsKeyboardFocusWithin;
            reader.Focus(); if (typing) box.Focus();
            var scroll=Scroll(); reader.UpdateLayout();
            var rect=first.GetCharacterRect(LogicalDirection.Forward);
            if (scroll!=null && !rect.IsEmpty) {
                if (rect.Top<scroll.VerticalOffset || rect.Bottom>scroll.VerticalOffset+scroll.ViewportHeight)
                    scroll.ScrollToVerticalOffset(Math.Max(0,rect.Top-scroll.ViewportHeight/3));
            } else {
                var element=first.Parent as FrameworkContentElement; if (element!=null) element.BringIntoView();
            }
        }
        void FindSource(bool backwards) {
            string query=Get<TextBox>("Query").Text, text=source.Text;
            if (query.Length==0 || text.Length==0) return;
            const StringComparison cmp=StringComparison.OrdinalIgnoreCase;
            int index;
            if (backwards) {
                index=source.SelectionStart>0 ? text.LastIndexOf(query,source.SelectionStart-1,cmp) : -1;
                if (index<0) index=text.LastIndexOf(query,cmp);
            } else {
                index=text.IndexOf(query,source.SelectionStart+source.SelectionLength,cmp);
                if (index<0) index=text.IndexOf(query,cmp);
            }
            if (index<0) { Get<Button>("FindNext").Content="Не найдено"; return; }
            Get<Button>("FindNext").Content="Далее"; source.Select(index,query.Length);
            source.ScrollToLine(source.GetLineIndexFromCharacterIndex(index));
        }
        void CloseFind() { Get<Border>("SourceSearch").Visibility=Visibility.Collapsed; if (mode==2) source.Focus(); else reader.Focus(); }
        void OpenLink(string url) {
            Guard(delegate {
                if (String.IsNullOrWhiteSpace(url)) return;
                if (url.StartsWith("#")) { JumpToHeading(Uri.UnescapeDataString(url.Substring(1))); return; }
                if (url.StartsWith("wiki:")) { OpenWiki(url.Substring(5)); return; }
                Uri target;
                if (Uri.TryCreate(url,UriKind.Absolute,out target) && (target.Scheme=="https" || target.Scheme=="http" || target.Scheme=="mailto")) {
                    Process.Start(new ProcessStartInfo(target.AbsoluteUri) { UseShellExecute=true }); return;
                }
                string local=MarkdownPage.LocalPath(doc.PathName==null ? null : Path.GetDirectoryName(doc.PathName),url.Split('#')[0]);
                if (local!=null && DocumentFile.IsMarkdown(local)) { OpenLinked(local,null); return; }
                MessageBox.Show(window,"Эта ссылка недоступна. Можно открыть веб-адрес или локальный Markdown-файл.","Folio");
            });
        }
        // Opens a linked document, keeping the library when the file belongs to it,
        // then scrolls to the heading the link names.
        void OpenLinked(string path,string anchor) {
            if (!String.Equals(path,doc.PathName,StringComparison.OrdinalIgnoreCase)) {
                bool inLibrary=folder!=null && path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
                OpenPath(path,!inLibrary);
                if (!String.Equals(path,doc.PathName,StringComparison.OrdinalIgnoreCase)) return;
            }
            if (!String.IsNullOrEmpty(anchor))
                window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate { JumpToHeading(anchor); }));
        }
        // Accepts a GitHub-style slug ("my-heading") or the heading text itself (Obsidian).
        void JumpToHeading(string anchor) {
            if (page==null || String.IsNullOrWhiteSpace(anchor)) return;
            Func<string,string> slug=text => Regex.Replace(text.Trim().ToLowerInvariant(),@"[^\p{L}\p{N}_ -]","").Replace(" ","-");
            var h=page.Headings.FirstOrDefault(a=>String.Equals(slug(a.Key),anchor.Trim(),StringComparison.OrdinalIgnoreCase) ||
                String.Equals(slug(a.Key),slug(anchor),StringComparison.OrdinalIgnoreCase));
            if (h.Value!=null) h.Value.BringIntoView();
        }
        void OpenWiki(string name) {
            int hash=name.IndexOf('#');
            string target=(hash<0 ? name : name.Substring(0,hash)).Trim(), anchor=hash<0 ? null : name.Substring(hash+1);
            if (target.Length==0) { JumpToHeading(anchor); return; }
            var path=ResolveWiki(target);
            if (path==null) {
                MessageBox.Show(window,"Документ «"+target+"» не найден ни рядом с этим файлом, ни в открытой библиотеке.","Folio",MessageBoxButton.OK,MessageBoxImage.Information);
                return;
            }
            if (!DocumentFile.IsMarkdown(path)) { MessageBox.Show(window,"Folio открывает по wiki-ссылкам только Markdown-файлы.","Folio"); return; }
            OpenLinked(path,anchor);
        }
        // [[name]] as Obsidian resolves it: name.md (or the exact file name) next to the
        // document, then at the library root, then anywhere inside the library.
        string ResolveWiki(string name) {
            name=name.Split('#')[0].Trim().Replace('/',Path.DirectorySeparatorChar);
            if (name.Length==0) return null;
            var candidates=Path.HasExtension(name) && !name.EndsWith(".") ? new List<string>{name} : new List<string>();
            foreach (var ext in new[]{".md",".markdown",".mdown",".mkd",".mkdn"}) candidates.Add(name+ext);
            var roots=new List<string>();
            if (doc.PathName!=null) roots.Add(Path.GetDirectoryName(doc.PathName));
            if (folder!=null && !roots.Contains(folder,StringComparer.OrdinalIgnoreCase)) roots.Add(folder);
            foreach (var root in roots) foreach (var candidate in candidates) {
                var path=MarkdownPage.LocalPath(root,candidate);
                if (path!=null && File.Exists(path)) return path;
            }
            string top=folder ?? (doc.PathName==null ? null : Path.GetDirectoryName(doc.PathName));
            if (top==null) return null;
            int visited=0;
            return FindInTree(top,candidates,0,ref visited);
        }
        static string FindInTree(string directory,List<string> candidates,int depth,ref int visited) {
            if (depth>12 || ++visited>5000) return null;
            try {
                foreach (var candidate in candidates) {
                    var path=Path.Combine(directory,candidate);
                    if (File.Exists(path) && MarkdownPage.LocalPath(directory,candidate)!=null) return Path.GetFullPath(path);
                }
                foreach (var sub in new DirectoryInfo(directory).GetDirectories().OrderBy(d=>d.Name,StringComparer.CurrentCultureIgnoreCase)) {
                    if ((sub.Attributes & FileAttributes.Hidden)!=0 || MarkdownPage.IsLink(sub.FullName)) continue;
                    var found=FindInTree(sub.FullName,candidates,depth+1,ref visited); if (found!=null) return found;
                }
            } catch (UnauthorizedAccessException) { } catch (IOException) { }
            return null;
        }
        void Item(ContextMenu menu,string title,Action action,bool selected=false,string keys=null) {
            var item=new MenuItem { Header=title,IsChecked=selected,InputGestureText=keys ?? "" };
            item.Click+=delegate { Guard(action); }; menu.Items.Add(item);
        }
        ContextMenu Menu(string owner) { return new ContextMenu { PlacementTarget=Get<Button>(owner),Placement=PlacementMode.Bottom }; }
        void More() {
            var menu=Menu("More");
            Item(menu,"Новый документ",New,false,"Ctrl+N");
            Item(menu,"Сохранить как…",delegate { Save(true); },false,"Ctrl+Shift+S");
            Item(menu,"Найти в документе",Find,false,"Ctrl+F");
            Item(menu,"Обновить библиотеку",BuildTree);
            menu.Items.Add(new Separator());
            var speed=new MenuItem { Header="Скорость прокрутки" };
            for (int i=0;i<ScrollSpeeds.Length;i++) {
                double value=ScrollSpeeds[i];
                var option=new MenuItem { Header=ScrollNames[i],IsChecked=Math.Abs(scrollSpeed-value)<0.01 };
                option.Click+=delegate { Guard(delegate { SetScrollSpeed(value); }); };
                speed.Items.Add(option);
            }
            menu.Items.Add(speed);
            Item(menu,rail ? "Развернуть библиотеку" : "Свернуть библиотеку",ToggleSidebar,false,"F9");
            menu.Items.Add(new Separator());
            Item(menu,"Проверить обновления",delegate { CheckUpdates(true); });
            Item(menu,"Проверять обновления при запуске",ToggleUpdateCheck,AutoUpdates);
            Item(menu,"О программе",delegate { About.Show(window); }); menu.IsOpen=true;
        }
        void Options() {
            var menu=Menu("ViewOptions");
            Item(menu,"Книжный шрифт",delegate { serif=true; RefreshView(); },serif);
            Item(menu,"Шрифт без засечек",delegate { serif=false; RefreshView(); },!serif);
            menu.Items.Add(new Separator());
            foreach (double s in new double[]{15,17,20,24}) { var n=s; Item(menu,"Размер текста "+s,delegate { fontSize=n; RefreshView(); },fontSize==s); }
            menu.Items.Add(new Separator());
            foreach (double c in new double[]{600,760,1000}) { var n=c; Item(menu,c==600 ? "Узкая колонка" : c==760 ? "Обычная колонка" : "Широкая колонка",delegate { column=n; RefreshView(); },column==c); }
            menu.Items.Add(new Separator());
            Item(menu,"Увеличить",delegate { StepZoom(1); },false,"Ctrl +");
            Item(menu,"Уменьшить",delegate { StepZoom(-1); },false,"Ctrl −");
            Item(menu,zoom==100 ? "Масштаб 100 %" : "Сбросить масштаб ("+zoom+" %)",delegate { SetZoom(100); },false,"Ctrl+0");
            ((MenuItem)menu.Items[menu.Items.Count-1]).IsEnabled=zoom!=100;
            menu.IsOpen=true;
        }
        void RefreshView() { EndEdit(true,false); source.FontSize=fontSize*zoom/100.0; if (mode!=2) Render(true); }
        // Zoom as in a browser: Ctrl+wheel, Ctrl +/−, Ctrl+0. A badge at the top shows
        // the value with a reset button and hides 3 seconds after the last change.
        static readonly int[] ZoomSteps={50,67,75,80,90,100,110,125,150,175,200,250,300};
        int zoom=100;
        DispatcherTimer zoomTimer;
        void StepZoom(int direction) {
            int next=direction>0 ? ZoomSteps.FirstOrDefault(z=>z>zoom) : ZoomSteps.LastOrDefault(z=>z<zoom);
            SetZoom(next==0 ? zoom : next);
        }
        void SetZoom(int value) {
            zoom=Math.Max(ZoomSteps[0],Math.Min(ZoomSteps[ZoomSteps.Length-1],value));
            source.FontSize=fontSize*zoom/100.0;
            // Lay the page out again at the new size rather than scaling a picture of it:
            // text stays pixel-sharp (ClearType) at every zoom. Rapid steps are batched.
            zoomRender.Stop(); zoomRender.Start();
            Get<TextBlock>("ZoomValue").Text=zoom+" %";
            Get<Button>("ZoomReset").IsEnabled=zoom!=100;
            var badge=Get<Border>("ZoomBadge");
            badge.BeginAnimation(UIElement.OpacityProperty,null); badge.Opacity=1; badge.Visibility=Visibility.Visible;
            zoomTimer.Stop(); zoomTimer.Start();
        }
        DispatcherTimer zoomRender;
        void ApplyZoom() {
            zoomRender.Stop();
            EndEdit(true,false);
            if (mode==2) return;
            var scroll=Scroll();
            double ratio=scroll!=null && scroll.ExtentHeight>0 ? scroll.VerticalOffset/scroll.ExtentHeight : 0;
            Render(false);
            var shown=page;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate {
                var s=Scroll(); if (page==shown && s!=null) s.ScrollToVerticalOffset(ratio*s.ExtentHeight);
            }));
        }
        void HideZoomBadge() {
            var badge=Get<Border>("ZoomBadge");
            var fade=new System.Windows.Media.Animation.DoubleAnimation(0,TimeSpan.FromMilliseconds(220));
            fade.Completed+=delegate { if (!zoomTimer.IsEnabled) badge.Visibility=Visibility.Collapsed; };
            badge.BeginAnimation(UIElement.OpacityProperty,fade);
        }
        void Outline() {
            EndEdit(true,true);
            var menu=Menu("Outline");
            var outline=mode==2 ? new MarkdownPage(doc,fontSize,serif,false) : page;
            foreach (var entry in outline.Headings) {
                var heading=entry; int idx=menu.Items.Count;
                Item(menu,heading.Key,delegate {
                    if (mode==2) SetMode(0);
                    if (idx>=page.Headings.Count) return;
                    var element=page.Headings[idx].Value;
                    window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate { element.BringIntoView(); }));
                });
            }
            if (menu.Items.Count==0) menu.Items.Add(new MenuItem { Header="В документе нет заголовков",IsEnabled=false });
            menu.IsOpen=true;
        }
    }
}
