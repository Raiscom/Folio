using System;
using System.IO;
using System.IO.Packaging;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Xps;
using System.Windows.Xps.Packaging;

namespace Folio {
    // Print preview. The Windows 11 print dialog cannot preview WPF documents, so the
    // pages are laid out here first (through an in-memory XPS copy, which is exactly
    // what goes to the printer) and the system dialog opens only to pick a printer.
    internal sealed class PrintPreview {
        const string Layout = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
 Width='1000' Height='900' MinWidth='640' MinHeight='420' WindowStartupLocation='CenterOwner' ShowInTaskbar='False'
 Background='{DynamicResource Desk}' FontFamily='Segoe UI' FontSize='14' Foreground='{DynamicResource Text}' UseLayoutRounding='True' TextOptions.TextFormattingMode='Display'>
 <DockPanel>
  <Border DockPanel.Dock='Top' Background='{DynamicResource Surface}' BorderBrush='{DynamicResource Line}' BorderThickness='0,0,0,1' Padding='16,9'>
   <DockPanel>
    <Button x:Name='CloseButton' DockPanel.Dock='Right' Content='Закрыть' ToolTip='Закрыть просмотр (Esc)'/>
    <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
     <Button x:Name='PrintButton' Background='{DynamicResource Primary}' Foreground='{DynamicResource PrimaryText}' FontWeight='SemiBold' ToolTip='Выбрать принтер и напечатать (Ctrl+P)'/>
     <Border Width='1' Height='21' Background='{DynamicResource Line}' Margin='12,0'/>
     <Border Background='{DynamicResource Segment}' Padding='3' CornerRadius='7'>
      <StackPanel Orientation='Horizontal'><Button x:Name='Portrait' Content='Книжная'/><Button x:Name='Landscape' Content='Альбомная'/></StackPanel>
     </Border>
     <Border Width='1' Height='21' Background='{DynamicResource Line}' Margin='12,0'/>
     <Button x:Name='ZoomOut' Content='−' FontSize='17' Padding='11,2' ToolTip='Уменьшить (Ctrl+колесо мыши)'/>
     <Button x:Name='ZoomIn' Content='+' FontSize='17' Padding='11,2' ToolTip='Увеличить (Ctrl+колесо мыши)'/>
     <Button x:Name='WholePage' Content='Страница целиком'/>
     <Button x:Name='PageWidth' Content='По ширине'/>
     <TextBlock x:Name='PageCount' VerticalAlignment='Center' Margin='14,0,0,0' Foreground='{DynamicResource Muted}' FontSize='13'/>
    </StackPanel>
   </DockPanel>
  </Border>
  <DocumentViewer x:Name='Viewer' Focusable='True'>
   <DocumentViewer.Template>
    <ControlTemplate TargetType='DocumentViewer'>
     <ScrollViewer x:Name='PART_ContentHost' CanContentScroll='True' HorizontalScrollBarVisibility='Auto' VerticalScrollBarVisibility='Auto' Focusable='False' Background='{DynamicResource Desk}'/>
    </ControlTemplate>
   </DocumentViewer.Template>
  </DocumentViewer>
 </DockPanel>
</Window>";

        readonly Window window;
        readonly DocumentViewer viewer;
        readonly string title;
        readonly Func<Size,FlowDocument> build;
        bool landscape;
        Package package; XpsDocument xps; Uri packageUri;

        internal static void Show(Window owner, string title, Func<Size,FlowDocument> build) {
            new PrintPreview(owner, title, build).window.ShowDialog();
        }

        PrintPreview(Window owner, string title, Func<Size,FlowDocument> build) {
            this.title = title; this.build = build;
            window = (Window)XamlReader.Parse(Layout);
            window.Owner = owner; window.Icon = owner.Icon; Palette.TitleBar(window);
            window.Title = "Предварительный просмотр — " + title;
            viewer = (DocumentViewer)window.FindName("Viewer");
            Get<Button>("PrintButton").Content = Symbols.Label("print", "Печать…");
            Get<Button>("PrintButton").Click += delegate { Guard(PrintNow); };
            Get<Button>("CloseButton").Click += delegate { window.Close(); };
            Get<Button>("Portrait").Click += delegate { Guard(delegate { SetLandscape(false); }); };
            Get<Button>("Landscape").Click += delegate { Guard(delegate { SetLandscape(true); }); };
            Get<Button>("ZoomIn").Click += delegate { viewer.IncreaseZoom(); };
            Get<Button>("ZoomOut").Click += delegate { viewer.DecreaseZoom(); };
            Get<Button>("WholePage").Click += delegate { viewer.FitToHeight(); };
            Get<Button>("PageWidth").Click += delegate { viewer.FitToWidth(); };
            window.PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; window.Close(); }
                else if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Guard(PrintNow); }
            };
            window.Closed += delegate { Release(); };
            window.Loaded += delegate { Guard(delegate { SetLandscape(false); }); };
        }

        T Get<T>(string name) where T : class { return (T)window.FindName(name); }

        void Guard(Action action) {
            try { action(); } catch (Exception e) {
                if (e is OutOfMemoryException) throw;
                MessageBox.Show(window, e.GetBaseException().Message, "Folio", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void SetLandscape(bool value) {
            landscape = value;
            foreach (var pair in new[] { Tuple.Create("Portrait", !value), Tuple.Create("Landscape", value) }) {
                var b = Get<Button>(pair.Item1);
                b.Background = pair.Item2 ? Palette.Current["Surface"] : System.Windows.Media.Brushes.Transparent;
                b.BorderBrush = pair.Item2 ? Palette.Current["Rule"] : System.Windows.Media.Brushes.Transparent;
                b.FontWeight = pair.Item2 ? FontWeights.SemiBold : FontWeights.Normal;
            }
            Render(PaperSize());
        }

        // Printable area of the default printer; A4 when there is no printer at all.
        Size PaperSize() {
            Size size = new Size(793.7, 1122.5);
            try {
                var dialog = new PrintDialog();
                if (dialog.PrintableAreaWidth > 0 && dialog.PrintableAreaHeight > 0)
                    size = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
            } catch (Exception e) { if (e is OutOfMemoryException) throw; }
            bool wide = size.Width > size.Height;
            return wide == landscape ? size : new Size(size.Height, size.Width);
        }

        void Render(Size size) {
            Release();
            var flow = build(size);
            var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
            paginator.PageSize = size;
            packageUri = new Uri("pack://folio-preview-" + Guid.NewGuid().ToString("N") + ".xps");
            package = Package.Open(new MemoryStream(), FileMode.Create, FileAccess.ReadWrite);
            PackageStore.AddPackage(packageUri, package);
            xps = new XpsDocument(package, CompressionOption.NotCompressed, packageUri.AbsoluteUri);
            XpsDocument.CreateXpsDocumentWriter(xps).Write(paginator);
            var pages = xps.GetFixedDocumentSequence();
            viewer.Document = pages;
            int count = pages.DocumentPaginator.PageCount;
            Get<TextBlock>("PageCount").Text = count + " " + (count % 10 == 1 && count % 100 != 11 ? "страница" :
                count % 10 >= 2 && count % 10 <= 4 && (count % 100 < 12 || count % 100 > 14) ? "страницы" : "страниц");
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate { viewer.FitToHeight(); }));
        }

        void Release() {
            viewer.Document = null;
            if (xps != null) { xps.Close(); xps = null; }
            if (packageUri != null) { PackageStore.RemovePackage(packageUri); packageUri = null; }
            if (package != null) { package.Close(); package = null; }
        }

        void PrintNow() {
            var dialog = new PrintDialog();
            dialog.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
            if (dialog.ShowDialog() != true) return;
            // Lay out again for the printer and paper actually chosen.
            var size = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
            var flow = build(size);
            var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
            paginator.PageSize = size;
            dialog.PrintDocument(paginator, title);
            window.Close();
        }
    }
}
