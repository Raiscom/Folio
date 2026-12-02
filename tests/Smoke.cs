// Standalone GUI regression check. Run in a temporary directory with just Folio.exe.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class Smoke {
    static Window window;
    static FlowDocumentScrollViewer reader;
    static string path;
    static int result;
    static void DoubleClick(ContentElement target) {
        var e=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left);
        typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount").SetValue(e,2,null);
        e.RoutedEvent=ContentElement.MouseLeftButtonDownEvent; target.RaiseEvent(e);
    }
    static string settingsPath;
    delegate bool WindowVisitor(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent,WindowVisitor visit,IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint process);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
    static string ClassOf(IntPtr hwnd) { var name=new StringBuilder(256); GetClassName(hwnd,name,name.Capacity); return name.ToString(); }
    static IntPtr FindDialog() {
        IntPtr found=IntPtr.Zero; uint me=(uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        EnumWindows(delegate(IntPtr h,IntPtr d) {
            uint pid; GetWindowThreadProcessId(h,out pid);
            if (pid==me && IsWindowVisible(h) && ClassOf(h)=="#32770") { found=h; return false; }
            return true;
        },IntPtr.Zero);
        return found;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int size);
    static string ChildTexts(IntPtr dialog) {
        var texts=new StringBuilder();
        EnumChildWindows(dialog,delegate(IntPtr h,IntPtr d) { var t=new StringBuilder(512); GetWindowText(h,t,512); if (t.Length>0) texts.Append(t).Append(" ; "); return true; },IntPtr.Zero);
        return texts.ToString();
    }
    static string ChildClasses(IntPtr dialog) {
        var names=new StringBuilder();
        EnumChildWindows(dialog,delegate(IntPtr h,IntPtr d) { names.Append(ClassOf(h)).Append(' '); return true; },IntPtr.Zero);
        return names.ToString();
    }
    static void SetClipboard(string text) {
        // Another program may briefly hold the clipboard.
        for (int attempt=0;;attempt++) {
            try { Clipboard.SetText(text); return; }
            catch (COMException) { if (attempt>=10) throw; Pump(100); }
        }
    }
    static TextBox InlineEditor(FlowDocument document) {
        for (var p=document.ContentStart; p!=null; p=p.GetNextContextPosition(LogicalDirection.Forward)) {
            var e=p.GetAdjacentElement(LogicalDirection.Forward);
            var inline=e as InlineUIContainer; if (inline!=null && inline.Child is TextBox) return (TextBox)inline.Child;
            var block=e as BlockUIContainer; if (block!=null && block.Child is TextBox) return (TextBox)block.Child;
        }
        return null;
    }
    static void Pump(int ms=50) {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(ms) };
        timer.Tick+=delegate { timer.Stop(); frame.Continue=false; }; timer.Start(); Dispatcher.PushFrame(frame);
    }
    static void Check(bool value,string label) { if (!value) throw new Exception(label); Console.WriteLine("OK  "+label); }
    static void Click(string name) { ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    static void Snapshot(string file) { SnapshotOf(window,file); }
    static T FindVisual<T>(Visual parent) where T:Visual {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) {
            var child=VisualTreeHelper.GetChild(parent,i) as Visual; if (child==null) continue;
            var match=child as T ?? FindVisual<T>(child); if (match!=null) return match;
        }
        return null;
    }
    static void SnapshotVisual(FrameworkElement surface,string file) {
        var bmp=new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth)+20,(int)Math.Ceiling(surface.ActualHeight)+20,96,96,PixelFormats.Pbgra32);
        var frame=new DrawingVisual();
        using (var dc=frame.RenderOpen()) {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFA,0xF9,0xF5)),null,new Rect(0,0,bmp.Width,bmp.Height));
            dc.DrawRectangle(new VisualBrush(surface),null,new Rect(0,0,surface.ActualWidth,surface.ActualHeight));
        }
        bmp.Render(frame); var enc=new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var stream=File.Create(file)) enc.Save(stream);
    }
    static void SnapshotOf(Window target,string file) {
        target.UpdateLayout();
        var surface=(FrameworkElement)target.Content;
        var bmp=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,PixelFormats.Pbgra32);
        var paper=new DrawingVisual(); using (var dc=paper.RenderOpen()) dc.DrawRectangle(target.Background,null,new Rect(0,0,bmp.Width,bmp.Height));
        bmp.Render(paper); bmp.Render(surface); var enc=new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var stream=File.Create(file)) enc.Save(stream);
    }
    static void Run() {
        window=Application.Current.MainWindow; reader=(FlowDocumentScrollViewer)window.FindName("Reader");
        var source=(TextBox)window.FindName("Source");
        Check(window.Title.Contains("Знакомство.md"),"standalone welcome");
        Snapshot("welcome.png");
        // Open the fixture through the public file-drop entry point.
        var data=new DataObject(DataFormats.FileDrop,new[]{path});
        var ctor=typeof(DragEventArgs).GetConstructors(BindingFlags.NonPublic|BindingFlags.Instance)
            .First(c=>c.GetParameters().Length==5);
        var drop=(DragEventArgs)ctor.Invoke(new object[]{data,DragDropKeyStates.None,DragDropEffects.Copy,window,new Point(10,10)});
        drop.RoutedEvent=UIElement.PreviewDropEvent; window.RaiseEvent(drop); Pump();
        Check(window.Title.Contains("Запись.md"),"file drop");
        var section=(Section)reader.Document.Blocks.FirstBlock;
        var heading=(Paragraph)section.Blocks.FirstBlock;
        var run=(Run)heading.Inlines.FirstInline;
        window.UpdateLayout(); Pump();
        // Raise the double-click on the text itself. Posted mouse messages only
        // reach WPF while the test window is in the foreground, which Windows
        // does not guarantee for a process started from a console.
        DoubleClick(run); Pump(200);
        var editor=InlineEditor(reader.Document);
        Check(editor!=null && editor!=source && editor.Text=="Заголовок","double-click enters inline editing from reading mode");
        var menu=editor.ContextMenu;
        Check(menu!=null,"inline editor has its own context menu");
        editor.Focus(); menu.IsOpen=true; Pump(200);
        var focusedItem=System.Windows.Input.Keyboard.FocusedElement as DependencyObject;
        if (focusedItem!=null) Console.WriteLine("    focus while menu open: "+focusedItem.GetType().Name);
        Check(menu.IsOpen && InlineEditor(reader.Document)==editor,"right-click menu keeps inline editing open");
        SetClipboard("Новый");
        editor.SelectAll();
        var paste=menu.Items.OfType<MenuItem>().First(m=>m.Command==System.Windows.Input.ApplicationCommands.Paste);
        typeof(MenuItem).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(paste,null); Pump(200);
        Check(InlineEditor(reader.Document)==editor && editor.Text=="Новый","paste from the context menu");
        editor.Focus(); Pump(200);
        Check(InlineEditor(reader.Document)==editor,"editing continues after the menu closes");
        editor.Text="Новый заголовок";
        Click("Save");
        string changed=File.ReadAllText(path);
        Check(changed==Original.Replace("Заголовок","Новый заголовок"),"inline save preserves all other source and CRLF");
        Check(File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[]{239,187,191}),"UTF-8 BOM preserved");
        Click("CodeMode");
        Check(source.Text.StartsWith("# Новый заголовок"),"synchronized source");
        source.AppendText("\r\nЕщё абзац."); Click("ReadMode"); Click("Save");
        Check(File.ReadAllText(path)==changed+"\r\nЕщё абзац.","source changes saved from reading mode");
        Click("EditMode"); Click("AddParagraph");
        editor=InlineEditor(reader.Document);
        Check(editor!=null && editor!=source,"add paragraph editor");
        editor.Text="Последняя строка."; Click("ReadMode"); Click("Save");
        Check(File.ReadAllText(path).EndsWith("\r\n\r\nПоследняя строка."),"paragraph appended on mode switch");
        // Ensure the same renderer used by printing paginates offscreen, without a printer.
        var asm=AppDomain.CurrentDomain.GetAssemblies().First(a=>a.GetName().Name=="Folio");
        var file=asm.GetType("Folio.DocumentFile").GetMethod("Open").Invoke(null,new object[]{path});
        var page=Activator.CreateInstance(asm.GetType("Folio.MarkdownPage"),BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{file,14d,true,true,null,1d},null);
        var flow=(FlowDocument)page.GetType().GetField("Document",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(page);
        flow.PagePadding=new Thickness(42); var paginator=((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize=new Size(760,980); paginator.ComputePageCount();
        Check(paginator.PageCount>0 && paginator.GetPage(0).Visual!=null,"formatted print pages");
        var storage=asm.GetType("Folio.DocumentFile");
        string mixed=Path.Combine(Path.GetDirectoryName(path),"mixed.md");
        File.WriteAllText(mixed,"# Один\r\n\n**Два**\rТри",new UnicodeEncoding(false,true,true));
        var mixedDoc=storage.GetMethod("Open").Invoke(null,new object[]{mixed});
        storage.GetProperty("Text").SetValue(mixedDoc,"# Раз\n\n**Два**\nТри\nФинал",null);
        storage.GetMethod("Write").Invoke(mixedDoc,new object[]{mixed});
        Check(File.ReadAllText(mixed)=="# Раз\r\n\n**Два**\rТри\r\nФинал","preserve mixed newlines and UTF-16 data");
        Check(File.ReadAllBytes(mixed).Take(2).SequenceEqual(new byte[]{255,254}),"UTF-16 BOM preserved");
        File.AppendAllText(mixed,"извне",Encoding.Unicode);
        Check(!(bool)storage.GetMethod("DiskUnchanged").Invoke(mixedDoc,null),"external change detected");
        var local=page.GetType().GetMethod("LocalPath",BindingFlags.Static|BindingFlags.NonPublic);
        Check(local.Invoke(null,new object[]{fixturesDirectory(),"https://example.com/image.png"})==null,"remote image stays offline");
        Check(local.Invoke(null,new object[]{fixturesDirectory(),"//server/share/image.png"})==null &&
            local.Invoke(null,new object[]{fixturesDirectory(),"file://server/share/image.png"})==null,"network image path refused");
        Check((string)local.Invoke(null,new object[]{fixturesDirectory(),"../Folio.exe"})==Path.GetFullPath("Folio.exe"),"relative path to parent folder");
        var tree=(TreeView)window.FindName("Files");
        Check(tree.Items.Count>=2,"folder lists Markdown documents");
        var neighbor=tree.Items.OfType<TreeViewItem>().First(t=>(string)t.Tag==Path.Combine(Path.GetDirectoryName(path),"Вторая.md"));
        neighbor.IsSelected=true; Pump();
        Check(window.Title.Contains("Вторая.md"),"open another file from library");
        string shown=new TextRange(reader.Document.ContentStart,reader.Document.ContentEnd).Text;
        Check(shown.Contains("Сноска внизу.") && Elements<Hyperlink>(reader.Document).Any(h=>(h.ToolTip as string)=="Сноска 1"),"footnote and its reference shown");
        Check(Elements<List>(reader.Document).First().MarkerStyle==TextMarkerStyle.None,"checklist without extra bullets");
        var wiki=Elements<Hyperlink>(reader.Document).FirstOrDefault(h=>(h.ToolTip as string)=="Третья");
        Check(wiki!=null && new TextRange(wiki.ContentStart,wiki.ContentEnd).Text=="третий файл" && !shown.Contains("[["),"wiki link [[note|label]] shown as a link");
        Check(Elements<InlineUIContainer>(reader.Document).Any(c=>c.Child is Image),"wiki embed ![[pic.png]] shows the picture");
        Click("FindNext"); ((TextBox)window.FindName("Query")).Text="ЖИРНЫМ И"; Click("FindNext");
        Check(reader.Selection.Text=="жирным и","reading-mode search across formatting");
        Elements<Hyperlink>(reader.Document).First(h=>(h.ToolTip as string)=="sub/Третья.md").RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent)); Pump();
        Check(window.Title.Contains("Третья.md") && ((TextBlock)window.FindName("FolderLabel")).Text=="fixtures","link inside library keeps the library");
        Elements<Hyperlink>(reader.Document).First(h=>(h.ToolTip as string)=="Вторая#Другой файл").RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent)); Pump(300);
        Check(window.Title.Contains("Вторая.md"),"wiki link [[note#heading]] opens the note");
        var sideWidth=(ColumnDefinition)window.FindName("SideWidth");
        Click("ToggleSide");
        Check(sideWidth.Width.Value==64 && tree.Visibility==Visibility.Collapsed && ((Button)window.FindName("OpenFile")).IsVisible,"sidebar collapses to an icon strip");
        Snapshot("rail.png");
        Check(File.ReadAllText(settingsPath).Contains("sidebar=icons"),"collapsed sidebar remembered");
        Click("Guide"); Pump(); Check(window.Title.Contains("Знакомство.md"),"return to built-in guide");
        Click("Collapse");
        Check(sideWidth.Width.Value==236 && tree.Visibility==Visibility.Visible,"sidebar expands again");
        // Browser-style zoom: the badge shows the value, the text column widens with the
        // text, and the badge hides by itself 3 seconds after the last change.
        var badge=(Border)window.FindName("ZoomBadge");
        Click("ZoomInBadge"); Click("ZoomInBadge"); Pump(400);
        double padding=reader.Document.PagePadding.Left;
        double areaWidth=((Grid)window.FindName("PageArea")).ActualWidth;
        double shownColumn=areaWidth-2*padding;
        // 760 px column × 125 %, or the whole width minus the 38 px minimum margins if narrower.
        double wanted=Math.Min(760*1.25,areaWidth-2*38);
        Check(badge.IsVisible && ((TextBlock)window.FindName("ZoomValue")).Text=="125 %","zoom badge shows 125 %");
        // Zoom lays the page out again at the larger size instead of stretching a picture of it,
        // so text keeps pixel-sharp ClearType rendering.
        Check(reader.Zoom==100 && Math.Abs(reader.Document.FontSize-17*1.25)<0.01 && TextOptions.GetTextFormattingMode(reader.Document)==TextFormattingMode.Display,
            "zoom re-lays the page at 125 % size (sharp text)");
        Check(Math.Abs(shownColumn-wanted)<2 && shownColumn>760,"zoomed text column widens with the text ("+Math.Round(shownColumn)+" px)");
        // The README uses this picture: without the test's made-up update.
        var notice=(Border)window.FindName("UpdateBar"); var noticeShown=notice.Visibility; notice.Visibility=Visibility.Collapsed; Pump(100);
        Snapshot("zoom.png");
        notice.Visibility=noticeShown;
        Click("ZoomReset"); Pump(400);
        Check(Math.Abs(reader.Document.FontSize-17)<0.01,"zoom reset to 100 %");
        Pump(3600);
        Check(!badge.IsVisible,"zoom badge hides after 3 seconds");
        // Styled menu (rendered for a visual check in menu.png).
        Click("More"); Pump(300);
        var menuRoot=PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s=>s.RootVisual).Where(v=>v!=null)
            .Select(v=>v as ContextMenu ?? FindVisual<ContextMenu>(v)).FirstOrDefault(m=>m!=null && m.IsOpen);
        Check(menuRoot!=null && menuRoot.OverridesDefaultStyle,"⋯ menu uses Folio's menu style");
        var speedItem=menuRoot.Items.OfType<MenuItem>().First(m=>(m.Header as string)=="Скорость прокрутки");
        Check(string.Join(",",speedItem.Items.OfType<MenuItem>().Select(m=>(string)m.Header))=="Стандартная,Быстрая","scroll speeds: standard and fast");
        // "About" shows the author's copyright; the library licences stay reachable.
        var aboutItem=menuRoot.Items.OfType<MenuItem>().First(m=>(m.Header as string)=="О программе");
        string aboutOwner=null, aboutSummary=null; bool componentsShown=false;
        var aboutWait=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(250) }; int aboutTries=0;
        aboutWait.Tick+=delegate {
            var about=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="О программе Folio");
            if (about==null || !about.IsLoaded) { if (++aboutTries>30) aboutWait.Stop(); return; }
            aboutWait.Stop();
            try {
                aboutSummary=((TextBlock)about.FindName("Summary")).Text; aboutOwner=((TextBlock)about.FindName("Owner")).Text;
                ((Hyperlink)about.FindName("Components")).RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent)); Pump(200);
                var licences=(TextBox)about.FindName("Text");
                componentsShown=licences.IsVisible && licences.Text.Contains("Markdig") && licences.Text.Contains("Alexandre Mutel");
                SnapshotOf(about,"about.png");
            } finally { about.Close(); }
        };
        aboutWait.Start();
        // A menu item raises Click only after its menu has closed, so wait for the window.
        typeof(MenuItem).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(aboutItem,null);
        for (int i=0;i<40 && aboutOwner==null && aboutWait.IsEnabled;i++) Pump(100);
        aboutWait.Stop();
        Check(aboutOwner=="© 2026 Talulah (Raiscom)","About shows the author's copyright");
        Check(componentsShown,"library licences one click away");
        var installedSummary=(string)AppDomain.CurrentDomain.GetAssemblies().First(x=>x.GetName().Name=="Folio").GetType("Folio.About").GetMethod("Summary",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{true});
        Check(aboutSummary.Contains("без установки") && !installedSummary.Contains("ереносим") && !installedSummary.Contains("без установки"),"About describes the portable and the installed copy differently");
        Click("More"); Pump(300);
        menuRoot=PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s=>s.RootVisual).Where(v=>v!=null)
            .Select(v=>v as ContextMenu ?? FindVisual<ContextMenu>(v)).FirstOrDefault(m=>m!=null && m.IsOpen);
        speedItem=menuRoot.Items.OfType<MenuItem>().First(m=>(m.Header as string)=="Скорость прокрутки");
        speedItem.IsSubmenuOpen=true; Pump(300);
        SnapshotVisual(menuRoot,"menu.png");
        menuRoot.IsOpen=false; Pump();
        // Wheel step = Windows lines per notch × 16 px × chosen speed (1.75 by default).
        var area=(Grid)window.FindName("PageArea");
        var scroll=(ScrollViewer)reader.Template.FindName("PART_ContentHost",reader);
        scroll.ScrollToTop(); Pump();
        var wheel=new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,-120) { RoutedEvent=UIElement.PreviewMouseWheelEvent };
        area.RaiseEvent(wheel); Pump();
        double expected=Math.Min(scroll.ScrollableHeight,16.0*Math.Max(1,SystemParameters.WheelScrollLines)*1.75);
        Check(wheel.Handled && Math.Abs(scroll.VerticalOffset-expected)<1,"faster mouse wheel step ("+scroll.VerticalOffset+" px)");
        // Print opens Folio's own preview (the Windows 11 dialog shows none for WPF).
        int previewPages=0; bool turned=false;
        var wait=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(300) }; int waited=0;
        wait.Tick+=delegate {
            var preview=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title.StartsWith("Предварительный просмотр"));
            if (preview==null || !preview.IsLoaded) { if (++waited>30) wait.Stop(); return; }
            wait.Stop();
            try {
                var viewer=(DocumentViewer)preview.FindName("Viewer");
                Pump(300); previewPages=viewer.PageCount;
                SnapshotOf(preview,"preview.png");
                ((Button)preview.FindName("Landscape")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(300);
                var first=viewer.Document.DocumentPaginator.GetPage(0).Size;
                turned=first.Width>first.Height;
                SnapshotOf(preview,"preview-landscape.png");
            } finally { preview.Close(); }
        };
        wait.Start(); Click("Print"); wait.Stop();
        Check(previewPages>0,"print preview shows "+previewPages+" page(s)");
        Check(turned,"landscape preview");
        // The folder button must show the Explorer-style dialog (address bar and file view),
        // not the old tree-only one.
        string dialogClasses=null, dialogText=null;
        var poll=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(150) }; int tries=0;
        poll.Tick+=delegate {
            var dialog=FindDialog();
            if (dialog==IntPtr.Zero && ++tries<40) return;
            poll.Stop();
            if (dialog==IntPtr.Zero) return;
            dialogClasses=ChildClasses(dialog);
            var title=new StringBuilder(256); GetWindowText(dialog,title,256); dialogText=title.ToString()+" | "+ChildTexts(dialog);
            PostMessage(dialog,0x0111,new IntPtr(2),IntPtr.Zero);
        };
        poll.Start(); Click("OpenFolder"); poll.Stop();
        if (dialogClasses!=null && !dialogClasses.Contains("SHELLDLL_DefView")) Console.WriteLine("    dialog: "+dialogText+" / "+dialogClasses);
        Check(dialogClasses!=null && dialogClasses.Contains("SHELLDLL_DefView") && dialogClasses.Contains("Breadcrumb Parent"),"standard Explorer folder dialog");
        // The portable copy only announces a new version and links to the release page.
        var bar=(Border)window.FindName("UpdateBar"); var action=(Button)window.FindName("UpdateAction");
        for (int i=0;i<60 && bar.Visibility!=Visibility.Visible;i++) Pump(100);
        Check(bar.Visibility==Visibility.Visible && ((TextBlock)window.FindName("UpdateText")).Text.Contains("99.0") && (string)action.Content=="Скачать","portable copy announces a new release");
        Check(File.ReadAllText(settingsPath).IndexOf("updates.checked")<0,"a found update is offered again at the next start");
        // Updates are accepted only with Folio's own signature. System.Memory.dll carries a valid,
        // trusted Microsoft signature, so refusing it proves the publisher itself is checked.
        var folio=AppDomain.CurrentDomain.GetAssemblies().First(x=>x.GetName().Name=="Folio");
        var signed=folio.GetType("Folio.Updates").GetMethod("Signed",BindingFlags.Static|BindingFlags.NonPublic);
        string foreign=Path.GetFullPath("foreign.dll");
        using (var library=folio.GetManifestResourceStream("System.Memory.dll")) using (var copy=File.Create(foreign)) library.CopyTo(copy);
        var publisher=System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(foreign).Subject;
        Check((bool)signed.Invoke(null,new object[]{Path.GetFullPath("Folio.exe")}),"Folio's own signature accepted");
        Check(publisher.Contains("Microsoft") && !(bool)signed.Invoke(null,new object[]{foreign}),"file signed by another publisher refused");
    }
    static Color ColorOf(object brush) { return ((SolidColorBrush)brush).Color; }
    // Opens a button's menu and presses the item with this title.
    static void Choose(string button,string title) {
        Click(button); Pump(250);
        var open=PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s=>s.RootVisual).Where(v=>v!=null)
            .Select(v=>v as ContextMenu ?? FindVisual<ContextMenu>(v)).First(m=>m!=null && m.IsOpen);
        typeof(MenuItem).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(open.Items.OfType<MenuItem>().First(m=>(m.Header as string)==title),null);
        open.IsOpen=false; Pump(300);
    }
    static void InDialog(Action<Window> action) {
        var wait=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) }; int tries=0; bool done=false; Exception error=null;
        wait.Tick+=delegate {
            var dialog=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="Свои цвета");
            if (dialog==null || !dialog.IsLoaded) { if (++tries>40) wait.Stop(); return; }
            wait.Stop();
            try { action(dialog); done=true; } catch (Exception e) { error=e; }
            finally { if (dialog.IsVisible) dialog.Close(); }
        };
        wait.Start(); Click("ThemeCustom");
        for (int i=0;i<60 && !done && error==null && wait.IsEnabled;i++) Pump(100);
        wait.Stop(); if (error!=null) throw error; if (!done) throw new Exception("colour dialog did not open"); Pump(300);
    }
    // Runs in a process of its own ("check.exe themes"), next to the main part.
    static void Themes() {
        window=Application.Current.MainWindow; reader=(FlowDocumentScrollViewer)window.FindName("Reader");
        var folio=AppDomain.CurrentDomain.GetAssemblies().First(x=>x.GetName().Name=="Folio");
        const BindingFlags any=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        var type=folio.GetType("Folio.Palette"); var area=(Grid)window.FindName("PageArea"); var sidebar=(Grid)window.FindName("Sidebar");
        Func<object,string,Color> color=(palette,role) => (Color)type.GetMethod("ColorOf",any).Invoke(palette,new object[]{role});
        Func<Color,Color,double> contrast=(x,y) => (double)type.GetMethod("Contrast",any).Invoke(null,new object[]{x,y});
        Func<string,Color> hex=x => (Color)ColorConverter.ConvertFromString(x);
        // Every text and background pair used by the interface, for a wide range of page colours.
        var pairs=new[]{"Text/Page","Text/Surface","Text/MenuHover","Muted/Page","Muted/Wash","Muted/Status","Accent/Page","Accent/Wash","EditText/EditBar","PrimaryText/Primary",
            "SideText/Side","SideSoft/Side","SideStrong/SideSelected","InfoText/InfoBar","TipText/Tip"};
        var palettes=new System.Collections.Generic.Dictionary<string,object> { {"light",type.GetField("Light",any).GetValue(null)},{"dark",type.GetField("Dark",any).GetValue(null)} };
        foreach (var page in new[]{"#F4ECD8","#E9EAEC","#E6EFF5","#E3F0E6","#F6E9E8","#2B2E32","#16202E","#000000","#FFFFFF","#808080","#FF0000","#FFFF00","#0000FF","#00A050","#757575","#767676"})
            palettes[page]=type.GetMethod("Custom",any).Invoke(null,new object[]{hex(page),null,null});
        foreach (var side in new[]{"#FFFFFF","#FF8800","#808080","#000000"})
            palettes["side "+side]=type.GetMethod("Custom",any).Invoke(null,new object[]{hex("#F4ECD8"),null,hex(side)});
        double worst=99; string where="";
        foreach (var p in palettes) foreach (var pair in pairs) {
            var roles=pair.Split('/'); double c=contrast(color(p.Value,roles[0]),color(p.Value,roles[1]));
            if (c<worst) { worst=c; where=p.Key+" "+pair; }
        }
        Check(worst>=4.4,"text readable in every palette (lowest contrast "+worst.ToString("0.0")+", "+where+")");
        var paper=color(palettes["light"],"Page");
        Check(ColorOf(area.Background)==paper,"light mode by default");
        // Dark mode recolours the window and the page, keeps the document and is remembered.
        string title=window.Title; var before=reader.Document;
        var toggle=(Button)window.FindName("ThemeSwitch"); var own=(Button)window.FindName("ThemeCustom");
        Check((string)toggle.ToolTip=="Включить тёмный режим" && ColorOf(own.Background).A==0,"colour buttons in the top bar");
        Click("ThemeSwitch"); Pump(300);
        Check(ColorOf(area.Background)==color(palettes["dark"],"Page") && ColorOf(sidebar.Background)==color(palettes["dark"],"Side"),"dark mode recolours the window");
        Check(reader.Document!=before && ColorOf(reader.Document.Foreground)==color(palettes["dark"],"Ink") && window.Title==title,"dark mode recolours the page");
        Check(File.ReadAllText(settingsPath).Contains("theme=dark"),"mode remembered");
        int darkTitle; DwmGetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(window).Handle,20,out darkTitle,4);
        Check(darkTitle!=0,"dark title bar");
        Snapshot("theme-dark.png");
        Click("ViewOptions"); Pump(400);
        var shown=PresentationSource.CurrentSources.OfType<PresentationSource>().Select(x=>x.RootVisual).Where(v=>v!=null)
            .Select(v=>v as ContextMenu ?? FindVisual<ContextMenu>(v)).First(m=>m!=null && m.IsOpen);
        Check((string)toggle.ToolTip=="Включить светлый режим" && !shown.Items.OfType<MenuItem>().Any(m=>((string)m.Header).Contains("режим")),"modes moved from the menu to the button");
        SnapshotVisual(shown,"theme-dark-menu.png"); shown.IsOpen=false; Pump(200);
        var aboutTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(500) };
        aboutTimer.Tick+=delegate {
            var about=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="О программе Folio"); if (about==null) return;
            aboutTimer.Stop(); ((Hyperlink)about.FindName("OwnLicense")).RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent)); Pump(200); SnapshotOf(about,"theme-dark-about.png"); about.Close();
        };
        aboutTimer.Start(); Choose("More","О программе"); for (int i=0;i<30 && aboutTimer.IsEnabled;i++) Pump(100); aboutTimer.Stop();
        Click("CodeMode"); Pump(200); Snapshot("theme-dark-code.png");
        Check(ColorOf(((TextBox)window.FindName("Source")).Foreground)==color(palettes["dark"],"Ink"),"dark source editor");
        Click("EditMode"); Pump(200); Snapshot("theme-dark-edit.png"); Click("ReadMode"); Pump(200);
        // Paper stays white: printing uses the light colours in any mode.
        var file=folio.GetType("Folio.DocumentFile").GetMethod("Open").Invoke(null,new object[]{path});
        var printed=Activator.CreateInstance(folio.GetType("Folio.MarkdownPage"),any,null,new object[]{file,14d,true,true,null,1d},null);
        var sheet=(FlowDocument)printed.GetType().GetField("Document",any).GetValue(printed);
        Check(ColorOf(sheet.Foreground)==color(palettes["light"],"Ink"),"printing stays dark on white");
        // Own colours: shown at once, dropped on cancel, saved with "Готово".
        InDialog(delegate(Window dialog) {
            ((TextBox)dialog.FindName("Hex")).Text="#E6EFF5"; Pump(400);
            Check(ColorOf(area.Background)==hex("#E6EFF5"),"own background previewed at once");
        });
        Check(ColorOf(area.Background)==color(palettes["dark"],"Page") && ColorOf(reader.Document.Foreground)==color(palettes["dark"],"Ink"),"cancel restores the previous colours");
        InDialog(delegate(Window dialog) {
            var code=(TextBox)dialog.FindName("Hex"); code.Text="#F4ECD8"; Pump(300);
            SnapshotOf(dialog,"theme-dialog.png");
            ((Button)dialog.FindName("PickText")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); code.Text="#D8C8A8"; Pump(200);
            Check(((TextBlock)dialog.FindName("Contrast")).Text.Contains("трудно"),"poor contrast is pointed out");
            code.Text="#40301C"; Pump(200);
            ((Button)dialog.FindName("Done")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        string saved=File.ReadAllText(settingsPath);
        Check(ColorOf(area.Background)==hex("#F4ECD8") && ColorOf(reader.Document.Foreground)==hex("#40301C") &&
            saved.Contains("theme=custom") && saved.Contains("theme.page=#F4ECD8") && saved.Contains("theme.text=#40301C") && saved.Contains("theme.side=auto"),"own colours applied and saved");
        Snapshot("theme-custom.png");
        Check(ColorOf(own.Background)==ColorOf(window.FindResource("Segment")) && (string)toggle.ToolTip=="Включить тёмный режим","own colours marked on their button");
        Click("ThemeSwitch"); Pump(300);
        Check(ColorOf(area.Background)==color(palettes["dark"],"Page") && ColorOf(own.Background).A==0,"button returns from own colours to the last mode");
        Click("ThemeSwitch"); Pump(300);
        Check(ColorOf(area.Background)==paper && ColorOf(reader.Document.Foreground)==color(palettes["light"],"Ink"),"back to light mode");
        // Properties at the top of a file: a small block, neither a heading nor a rule.
        const string head="---\nname: icp-client-map\ndescription: Разработка карты клиентов и партнёров: проверка исходных данных, веб-поиск профиля клиентов, уточняющие вопросы, затем полная карта. Для любого продукта или услуги.\nmetadata:\n  type: skill\ntags: [рынок, клиенты]\n---";
        string note=Path.Combine(fixturesDirectory(),"Шапка.md"); File.WriteAllText(note,head+"\n\n# Карта клиентов\n\nТекст.\n");
        var ctor=typeof(DragEventArgs).GetConstructors(BindingFlags.NonPublic|BindingFlags.Instance).First(c=>c.GetParameters().Length==5);
        var drop=(DragEventArgs)ctor.Invoke(new object[]{new DataObject(DataFormats.FileDrop,new[]{note}),DragDropKeyStates.None,DragDropEffects.Copy,window,new Point(10,10)});
        drop.RoutedEvent=UIElement.PreviewDropEvent; window.RaiseEvent(drop); Pump(300); Snapshot("properties.png");
        var parts=reader.Document.Blocks.OfType<Section>().ToList(); var first=(Section)parts[0].Blocks.FirstBlock;
        Check(first.Blocks.Count==5 && first.Blocks.OfType<Paragraph>().All(p=>p.FontSize<reader.Document.FontSize) && ((Paragraph)parts[1].Blocks.FirstBlock).FontSize>30,"file properties shown as a small block");
        DoubleClick(parts[0]); Pump(300);
        var raw=InlineEditor(reader.Document);
        Check(raw!=null && raw.Text.Replace("\r","")==head,"properties edited as one block with their markers");
        raw.Text=raw.Text.Replace("skill","guide"); Click("Save");
        Check(File.ReadAllText(note)==head.Replace("skill","guide")+"\n\n# Карта клиентов\n\nТекст.\n","edited properties saved, the rest untouched");
        // A file that only starts with a horizontal rule stays ordinary text.
        File.WriteAllText(note,"---\n\nВступление: текст.\n\n---\n\n# Дальше\n");
        var ruled=Activator.CreateInstance(folio.GetType("Folio.MarkdownPage"),any,null,new object[]{folio.GetType("Folio.DocumentFile").GetMethod("Open").Invoke(null,new object[]{note}),14d,true,true,null,1d},null);
        Check(((FlowDocument)ruled.GetType().GetField("Document",any).GetValue(ruled)).Blocks.Count==4,"a leading horizontal rule is not taken for properties");
    }
    static System.Collections.Generic.IEnumerable<T> Elements<T>(FlowDocument document) where T:TextElement {
        for (var p=document.ContentStart; p!=null; p=p.GetNextContextPosition(LogicalDirection.Forward)) {
            var e=p.GetAdjacentElement(LogicalDirection.Forward) as T;
            if (e!=null && p.GetPointerContext(LogicalDirection.Forward)==TextPointerContext.ElementStart) yield return e;
        }
    }
    static string fixturesDirectory() { return Path.GetDirectoryName(path); }
    const string Original="# Заголовок\r\n\r\nСлово **жирным** и [ссылка][ref].\r\n\r\n| A | Б |\r\n|---|---|\r\n| 1 | 2 |\r\n\r\n[ref]: https://example.com\r\n";
    [STAThread] static int Main(string[] args) {
        string fixtures=Directory.CreateDirectory("fixtures").FullName;
        settingsPath=Path.GetFullPath("settings.ini");
        Environment.SetEnvironmentVariable("FOLIO_SETTINGS",settingsPath);
        // Never hand files to the user's own Folio, never ask the real GitHub.
        Environment.SetEnvironmentVariable("FOLIO_INSTANCE","smoke-"+Guid.NewGuid().ToString("N"));
        string feed=Path.GetFullPath("latest.json");
        File.WriteAllText(feed,"{\"tag_name\":\"v99.0\",\"html_url\":\"https://github.com/Raiscom/Folio/releases/tag/v99.0\",\"assets\":[]}");
        Environment.SetEnvironmentVariable("FOLIO_UPDATE_URL",new Uri(feed).AbsoluteUri);
        path=Path.Combine(fixtures,"Запись.md");
        File.WriteAllText(path,Original,new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(fixtures,"Вторая.md"),"# Другой файл\n\nСлово **жирным** и текст[^1].\n\n- [x] готово\n- [ ] нет\n\n[дальше](sub/Третья.md)\n\nСмотри [[Третья|третий файл]] и ![[pic.png]].\n\n[^1]: Сноска внизу.\n");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(fixtures,"sub")).FullName,"Третья.md"),"# Третий файл\n\nНазад: [[Вторая#Другой файл]]\n");
        // A small picture for the ![[pic.png]] embed, found by searching the library.
        var dot=new WriteableBitmap(4,4,96,96,PixelFormats.Bgr32,null); var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(dot));
        using (var stream=File.Create(Path.Combine(fixtures,"sub","pic.png"))) png.Save(stream);
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(650) };
        timer.Tick+=delegate {
            timer.Stop();
            try { if (args.Contains("themes")) Themes(); else Run(); } catch(Exception e) { result=1; Console.Error.WriteLine(e); if (window!=null) Snapshot("failure.png"); }
            // Avoid a save prompt if a failed assertion leaves the fixture dirty.
            Environment.Exit(result);
        };
        timer.Start();
        Assembly.LoadFrom(Path.GetFullPath("Folio.exe")).EntryPoint.Invoke(null,new object[]{new string[0]});
        return result;
    }
}
