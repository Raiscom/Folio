using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.TaskLists;
using Markdig.Extensions.Footnotes;
using MdTable = Markdig.Extensions.Tables.Table;
using MdRow = Markdig.Extensions.Tables.TableRow;
using MdCell = Markdig.Extensions.Tables.TableCell;
using MdBlock = Markdig.Syntax.Block;
using WBlock = System.Windows.Documents.Block;
using WInline = System.Windows.Documents.Inline;

namespace Folio {
    internal sealed class MarkdownPage {
        static MarkdownPipelineBuilder Features() {
            return new MarkdownPipelineBuilder().UsePipeTables().UseTaskLists()
                .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
                .UseAutoLinks().UseFootnotes().UsePreciseSourceLocation().DisableHtml();
        }
        static readonly MarkdownPipeline Plain = Features().Build(), WithProperties = Features().UseYamlFrontMatter().Build();
        // Properties at the top of a file ("---", "name: value", "---"). A file that merely
        // starts with a horizontal rule is ordinary text, so a "name:" must follow at once.
        static readonly System.Text.RegularExpressions.Regex PropertiesStart =
            new System.Text.RegularExpressions.Regex(@"\A---[ \t]*\n(?:#[^\n]*\n)*[\w""'][^\n:]*:(?:[ \t]|\n)");
        static readonly System.Text.RegularExpressions.Regex Property = new System.Text.RegularExpressions.Regex(@"^([\w""'][^:]*:)(?:[ \t]+(.*))?$");
        static MarkdownDocument Parse(string text) { return Markdown.Parse(text, PropertiesStart.IsMatch(text) ? WithProperties : Plain); }
        internal static readonly FontFamily Sans = new FontFamily("Source Sans 3, Segoe UI");
        internal static readonly FontFamily Serif = new FontFamily("PT Serif, Georgia");
        internal static readonly FontFamily Mono = new FontFamily("IBM Plex Mono, Consolas");
        // The screen follows the chosen colours; paper is white, so printing always uses the light ones.
        readonly Brush Ink, Muted, Green, Rule, Wash, QuoteBar;
        internal readonly FlowDocument Document = new FlowDocument();
        internal readonly List<KeyValuePair<string,TextElement>> Headings = new List<KeyValuePair<string,TextElement>>();
        internal readonly Dictionary<int,Run> TextRuns = new Dictionary<int,Run>();
        internal readonly Dictionary<int,Section> Sections = new Dictionary<int,Section>();
        // Footnote number in the text and the matching note at the end, for jumps both ways.
        readonly Dictionary<Footnote,TextElement> noteRefs = new Dictionary<Footnote,TextElement>(), notes = new Dictionary<Footnote,TextElement>();
        internal Action<Run,SourceSpan> EditRun;
        internal Action<Section,SourceSpan> EditBlock;
        internal Action<string> OpenLink;
        internal bool Editing;
        readonly DocumentFile file;
        readonly bool print;
        readonly double size;
        readonly FontFamily bodyFont;

        readonly Func<string,string> resolveWiki;
        internal MarkdownPage(DocumentFile file, double size, bool serif, bool print, Func<string,string> resolveWiki = null, double scale = 1) {
            this.file = file; this.print = print; this.size = size; bodyFont = serif ? Serif : Sans; this.resolveWiki = resolveWiki;
            var colors = print ? Palette.Light : Palette.Current;
            Ink = colors["Ink"]; Muted = colors["Muted"]; Green = colors["Accent"]; Rule = colors["Rule"]; Wash = colors["Wash"]; QuoteBar = colors["QuoteBar"];
            Document.FontFamily = bodyFont; Document.FontSize = size; Document.Foreground = Ink;
            Document.TextAlignment = TextAlignment.Left; Document.PagePadding = new Thickness(0);
            Document.ColumnWidth = Double.PositiveInfinity;
            var parsed = Parse(file.Text);
            int visible = 0;
            foreach (var node in parsed) {
                var block = RenderBlock(node); if (block == null) continue;
                // Attach the wrapper first so the block's content moves between text trees once.
                var section = new Section { Margin = new Thickness(0) };
                Document.Blocks.Add(section); section.Blocks.Add(block);
                // Markdig gathers footnote definitions from anywhere in the file into one
                // group, so the group has no single source span to edit as a block.
                if (!print && !(node is FootnoteGroup)) BindBlock(section,node.Span);
                visible++;
                if (file.Sample == "welcome" && visible == 2) AddCover();
            }
            if (scale != 1) foreach (var block in Document.Blocks) Scale(block, scale);
        }
        // Zoom: font sizes already follow `size`; this scales the fixed spacing and the
        // picture limits so the whole page grows together, laid out at real pixels.
        static Thickness Times(Thickness t, double k) { return new Thickness(t.Left*k, t.Top*k, t.Right*k, t.Bottom*k); }
        static bool Sized(Thickness t) { return !(Double.IsNaN(t.Left) || Double.IsNaN(t.Top) || Double.IsNaN(t.Right) || Double.IsNaN(t.Bottom)); }
        static void Scale(WBlock block, double k) {
            if (Sized(block.Margin)) block.Margin = Times(block.Margin, k);
            if (Sized(block.Padding)) block.Padding = Times(block.Padding, k);
            var section = block as Section;
            if (section != null) foreach (var child in section.Blocks) Scale(child, k);
            var list = block as System.Windows.Documents.List;
            if (list != null) foreach (var item in list.ListItems) foreach (var child in item.Blocks) Scale(child, k);
            var table = block as System.Windows.Documents.Table;
            if (table != null) foreach (var group in table.RowGroups) foreach (var row in group.Rows) foreach (var cell in row.Cells) {
                if (Sized(cell.Padding)) cell.Padding = Times(cell.Padding, k);
                foreach (var child in cell.Blocks) Scale(child, k);
            }
            var paragraph = block as Paragraph;
            if (paragraph != null) ScaleInlines(paragraph.Inlines, k);
            var container = block as BlockUIContainer;
            if (container != null) ScaleElement(container.Child, k);
        }
        static void ScaleInlines(InlineCollection inlines, double k) {
            foreach (var inline in inlines) {
                var span = inline as Span; if (span != null) ScaleInlines(span.Inlines, k);
                var ui = inline as InlineUIContainer; if (ui != null) ScaleElement(ui.Child, k);
            }
        }
        static void ScaleElement(UIElement element, double k) {
            var border = element as Border; if (border != null) element = border.Child;
            var image = element as FrameworkElement;
            if (image == null || element is TextBox) return;
            if (!Double.IsInfinity(image.MaxWidth)) image.MaxWidth *= k;
            if (!Double.IsInfinity(image.MaxHeight)) image.MaxHeight *= k;
            if (!Double.IsNaN(image.Height)) image.Height *= k;
        }
        void AddCover() {
            BitmapImage image;
            using (var stream = Program.Asset("lake.jpg")) image = ReadImage(stream, 1200);
            var view = new Image { Source=image, Stretch=Stretch.UniformToFill, Height=print ? 130 : 170, ToolTip="Лесное озеро" };
            var frame = new Border { Child=view, ClipToBounds=true };
            Document.Blocks.Add(new BlockUIContainer(frame) { Margin = new Thickness(0,6,0,13) });
        }
        void BindBlock(Section section, SourceSpan span) {
            section.Tag=span; Sections[span.Start]=section;
            section.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (e.OriginalSource is TextElement && (Editing || e.ClickCount == 2) && EditBlock != null) { e.Handled = true; EditBlock(section,span); }
            };
            // The menu is built on first right-click: one per block up front slows large documents.
            section.ContextMenuOpening += delegate {
                if (section.ContextMenu != null) return;
                var menu = new ContextMenu(); var item = new MenuItem { Header = "Изменить разметку блока" };
                item.Click += delegate { if (EditBlock != null) EditBlock(section,span); };
                menu.Items.Add(item); section.ContextMenu = menu;
            };
        }
        static string PlainText(ContainerInline parent) {
            var text = new System.Text.StringBuilder();
            if (parent != null) foreach (var n in parent) {
                if (n is LiteralInline) text.Append(((LiteralInline)n).Content.ToString());
                else if (n is CodeInline) text.Append(((CodeInline)n).Content);
                else if (n is HtmlEntityInline) text.Append(((HtmlEntityInline)n).Transcoded.ToString());
                else if (n is AutolinkInline) text.Append(((AutolinkInline)n).Url);
                else if (n is LineBreakInline) text.Append(' ');
                else if (n is ContainerInline) text.Append(PlainText((ContainerInline)n));
            }
            return text.ToString();
        }
        Paragraph Paragraph() {
            return new Paragraph { Margin = new Thickness(0,0,0,12), LineHeight = size*1.60 };
        }
        WBlock RenderBlock(MdBlock node) {
            var heading = node as HeadingBlock;
            if (heading != null) {
                double scale = heading.Level == 1 ? 2.48 : heading.Level == 2 ? 1.55 : 1.19;
                var p = new Paragraph { FontFamily=Serif, FontSize=size*scale, Foreground=Ink,
                    FontWeight=heading.Level<3 ? FontWeights.Normal : FontWeights.Bold, KeepWithNext=true,
                    Margin=new Thickness(0,heading.Level==1 && Headings.Count==0 ? 0 : 14,0,heading.Level==1 ? 12 : 9) };
                Inlines(p.Inlines,heading.Inline);
                Headings.Add(new KeyValuePair<string,TextElement>(PlainText(heading.Inline),p));
                return p;
            }
            var para = node as ParagraphBlock;
            if (para != null) { var p=Paragraph(); Inlines(p.Inlines,para.Inline); return p; }
            var quote = node as QuoteBlock;
            if (quote != null) {
                var q = new Section { Background=Wash, Foreground=Muted, BorderBrush=QuoteBar,
                    BorderThickness=new Thickness(3,0,0,0), Padding=new Thickness(16,10,15,1), Margin=new Thickness(0,3,0,14) };
                Children(q.Blocks,quote); return q;
            }
            var list = node as ListBlock;
            if (list != null) {
                int first; if (!Int32.TryParse(list.OrderedStart,out first) || first<1) first=1;
                // A checklist shows its check boxes instead of bullets.
                bool tasks = !list.IsOrdered && list.Count>0 && list.All(i => {
                    var item = (ContainerBlock)i; var p = item.Count>0 ? item[0] as ParagraphBlock : null;
                    return p!=null && p.Inline!=null && p.Inline.FirstChild is TaskList;
                });
                var result = new System.Windows.Documents.List { MarkerStyle=tasks ? TextMarkerStyle.None : list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    StartIndex=first, Margin=new Thickness(0,1,0,9), Padding=new Thickness(tasks ? 4 : 29,0,0,0) };
                foreach (ListItemBlock item in list) {
                    var li=new ListItem(); Children(li.Blocks,item);
                    foreach (var child in li.Blocks.OfType<Paragraph>()) child.Margin = new Thickness(0,0,0,list.IsLoose ? 7 : 2);
                    result.ListItems.Add(li);
                }
                return result;
            }
            var properties = node as Markdig.Extensions.Yaml.YamlFrontMatterBlock;
            if (properties != null) return PropertiesBlock(properties);
            var code = node as CodeBlock;
            if (code != null) {
                var section = new Section { Background=Wash, Padding=new Thickness(15,11,15,13), Margin=new Thickness(0,3,0,15) };
                var fence = node as FencedCodeBlock;
                if (fence!=null && !String.IsNullOrWhiteSpace(fence.Info))
                    section.Blocks.Add(new Paragraph(new Run(fence.Info)) { FontFamily=Sans, FontSize=size*.72, Foreground=Muted, Margin=new Thickness(0,0,0,5) });
                section.Blocks.Add(new Paragraph(new Run(code.Lines.ToString())) { FontFamily=Mono, FontSize=size*.87, Margin=new Thickness(0), LineHeight=size*1.38 });
                return section;
            }
            var table=node as MdTable;
            if (table!=null) return TableBlock(table);
            var footnotes=node as FootnoteGroup;
            if (footnotes!=null) {
                var notesList=new System.Windows.Documents.List { MarkerStyle=TextMarkerStyle.Decimal, Padding=new Thickness(24,0,0,0), Margin=new Thickness(0) };
                foreach (var note in footnotes.OfType<Footnote>().OrderBy(n => n.Order)) {
                    var li=new ListItem(); Children(li.Blocks,note);
                    foreach (var child in li.Blocks.OfType<Paragraph>()) child.Margin=new Thickness(0,0,0,4);
                    notesList.ListItems.Add(li); notes[note]=li;
                }
                return new Section(notesList) { FontSize=size*.86, Foreground=Muted, BorderBrush=Rule,
                    BorderThickness=new Thickness(0,1,0,0), Padding=new Thickness(0,12,0,0), Margin=new Thickness(0,16,0,12) };
            }
            if (node is ThematicBreakBlock) return new Paragraph { BorderBrush=Rule, BorderThickness=new Thickness(0,0,0,1), FontSize=1, LineHeight=1, Margin=new Thickness(0,9,0,19) };
            if (node is LinkReferenceDefinitionGroup || node is LinkReferenceDefinition) return null;
            var container=node as ContainerBlock;
            if (container!=null) { var s=new Section(); Children(s.Blocks,container); return s; }
            var leaf=node as LeafBlock;
            return leaf==null ? null : new Paragraph(new Run(leaf.Lines.ToString()));
        }
        // Small and muted: reference details about the file, not part of its text.
        WBlock PropertiesBlock(LeafBlock source) {
            var section = new Section { Background=Wash, Foreground=Muted, FontFamily=Sans, FontSize=size*.78, Padding=new Thickness(15,10,15,8), Margin=new Thickness(0,0,0,20) };
            foreach (var raw in source.Lines.ToString().Replace("\r","").Split('\n')) {
                if (raw.Trim().Length==0) continue;
                string line = raw.TrimStart(); int indent = raw.Length-line.Length;
                var p = new Paragraph { Margin=new Thickness(Math.Min(indent,12)*5,0,0,3), LineHeight=size*1.18 };
                var match = Property.Match(line);
                if (match.Success) {
                    p.Inlines.Add(new Run(match.Groups[1].Value) { FontWeight=FontWeights.SemiBold, Foreground=Ink });
                    if (match.Groups[2].Length>0) p.Inlines.Add(new Run(" "+match.Groups[2].Value));
                } else p.Inlines.Add(new Run(line));
                section.Blocks.Add(p);
            }
            return section;
        }
        void Children(BlockCollection target, ContainerBlock parent) {
            foreach (var child in parent) { var b=RenderBlock(child); if (b!=null) target.Add(b); }
        }
        System.Windows.Documents.Table TableBlock(MdTable source) {
            var table=new System.Windows.Documents.Table { CellSpacing=0, Margin=new Thickness(0,3,0,17), FontFamily=Sans, FontSize=size*.88 };
            var rows=new TableRowGroup(); table.RowGroups.Add(rows);
            int width = source.OfType<MdRow>().Select(r => r.Count).DefaultIfEmpty(0).Max();
            for (int i=0;i<width;i++) table.Columns.Add(new TableColumn());
            foreach (MdRow srcRow in source) {
                var row=new TableRow { Background=srcRow.IsHeader ? Wash : Brushes.Transparent }; rows.Rows.Add(row);
                int i=0;
                foreach (MdCell srcCell in srcRow) {
                    var cell=new TableCell { Padding=new Thickness(9,7,9,7), BorderBrush=Rule, BorderThickness=new Thickness(0,0,0,1),
                        FontWeight=srcRow.IsHeader ? FontWeights.SemiBold : FontWeights.Normal };
                    if (i<source.ColumnDefinitions.Count) {
                        var align=source.ColumnDefinitions[i].Alignment;
                        if (align==Markdig.Extensions.Tables.TableColumnAlign.Right) cell.TextAlignment=TextAlignment.Right;
                        if (align==Markdig.Extensions.Tables.TableColumnAlign.Center) cell.TextAlignment=TextAlignment.Center;
                    }
                    Children(cell.Blocks,srcCell);
                    foreach (var p in cell.Blocks.OfType<Paragraph>()) { p.Margin=new Thickness(0); p.LineHeight=size*1.35; }
                    row.Cells.Add(cell); i++;
                }
            }
            return table;
        }
        void Inlines(InlineCollection target, ContainerInline parent) {
            if (parent == null) return;
            for (var n=parent.FirstChild; n!=null; n=n.NextSibling) {
                var literal=n as LiteralInline;
                if (literal!=null) { n=LiteralText(target,literal); continue; }
                var code=n as CodeInline;
                if (code!=null) { target.Add(new Run(code.Content) { FontFamily=Mono, FontSize=size*.88, Background=Wash, Foreground=Green }); continue; }
                var emphasis=n as EmphasisInline;
                if (emphasis!=null) {
                    var span=new Span();
                    if (emphasis.DelimiterChar=='~') span.TextDecorations=TextDecorations.Strikethrough;
                    else {
                        if (emphasis.DelimiterCount>=2) span.FontWeight=FontWeights.Bold;
                        if (emphasis.DelimiterCount%2!=0) span.FontStyle=FontStyles.Italic;
                    }
                    target.Add(span); Inlines(span.Inlines,emphasis); continue;
                }
                var link=n as LinkInline;
                if (link!=null) {
                    if (link.IsImage) {
                        var image=LocalImage(link.Url);
                        if (image!=null) target.Add(new InlineUIContainer(new Image { Source=image, MaxWidth=print ? 470 : 540,
                            MaxHeight=print ? 240 : 330, StretchDirection=StretchDirection.DownOnly, Stretch=Stretch.Uniform, ToolTip=PlainText(link) }));
                        else { var label=new Span { Foreground=Muted, FontStyle=FontStyles.Italic }; label.Inlines.Add(new Run("▧ ")); Inlines(label.Inlines,link); target.Add(label); }
                    } else { var h=Link(link.Url); target.Add(h); Inlines(h.Inlines,link); }
                    continue;
                }
                var auto=n as AutolinkInline;
                if (auto!=null) { var h=Link(auto.IsEmail ? "mailto:"+auto.Url : auto.Url); h.Inlines.Add(auto.Url); target.Add(h); continue; }
                var line=n as LineBreakInline;
                if (line!=null) { target.Add(line.IsHard ? (WInline)new LineBreak() : new Run(" ")); continue; }
                var entity=n as HtmlEntityInline;
                if (entity!=null) { target.Add(new Run(entity.Transcoded.ToString())); continue; }
                var footnote=n as FootnoteLink;
                if (footnote!=null && footnote.Footnote!=null) {
                    var note=footnote.Footnote;
                    var h=new Hyperlink(new Run(footnote.IsBackLink ? " ↩" : note.Order.ToString())) { Foreground=Green, TextDecorations=null,
                        ToolTip=footnote.IsBackLink ? "Вернуться к тексту" : "Сноска " + note.Order };
                    if (!footnote.IsBackLink) { h.BaselineAlignment=BaselineAlignment.Superscript; h.FontSize=size*.68; if (!noteRefs.ContainsKey(note)) noteRefs[note]=h; }
                    else h.Inlines.FirstInline.FontFamily=Sans;
                    bool back=footnote.IsBackLink;
                    h.Click+=delegate {
                        TextElement destination;
                        if (!Editing && (back ? noteRefs : notes).TryGetValue(note,out destination)) destination.BringIntoView();
                    };
                    target.Add(h); continue;
                }
                var task=n as TaskList;
                if (task!=null) { target.Add(new Run(task.Checked ? "☑ " : "☐ ") { Foreground=Green, FontFamily=Sans }); continue; }
                var children=n as ContainerInline; if (children!=null) Inlines(target,children);
            }
        }
        // A text run that can be edited in place; its span is the source it came from.
        Run SourceRun(string text, SourceSpan span) {
            var r=new Run(text) { Tag=span }; TextRuns[span.Start]=r;
            if (!print) r.MouseLeftButtonDown += delegate(object s,MouseButtonEventArgs e) {
                if ((Editing || e.ClickCount==2) && EditRun!=null) { e.Handled=true; EditRun(r,span); }
            };
            return r;
        }
        // Obsidian-style [[note]], [[note|label]], [[note#heading]] and ![[image.png]].
        // Markdig leaves them as several plain literals ("[", "[", "note", "]", "]"), so
        // adjacent literals copied verbatim from the source are joined before matching.
        static readonly System.Text.RegularExpressions.Regex WikiLink =
            new System.Text.RegularExpressions.Regex(@"(!?)\[\[([^\[\]\|\r\n]+?)(?:\|([^\[\]\r\n]+?))?\]\]");
        static bool Verbatim(LiteralInline literal) { return literal.Span.Start>=0 && literal.Content.Length==literal.Span.Length; }
        Markdig.Syntax.Inlines.Inline LiteralText(InlineCollection target, LiteralInline first) {
            var last=first; var text=new System.Text.StringBuilder(first.Content.ToString());
            if (Verbatim(first)) {
                for (var next=first.NextSibling as LiteralInline; next!=null && Verbatim(next) && next.Span.Start==last.Span.End+1; next=next.NextSibling as LiteralInline) {
                    text.Append(next.Content.ToString()); last=next;
                }
            }
            string joined=text.ToString();
            var matches=joined.Contains("[[") ? WikiLink.Matches(joined) : null;
            if (matches==null || matches.Count==0) {
                for (Markdig.Syntax.Inlines.Inline n=first; ; n=n.NextSibling) {
                    var l=(LiteralInline)n; target.Add(SourceRun(l.Content.ToString(),l.Span));
                    if (n==last) break;
                }
                return last;
            }
            int origin=first.Span.Start, at=0;
            foreach (System.Text.RegularExpressions.Match m in matches) {
                if (m.Index>at) target.Add(SourceRun(joined.Substring(at,m.Index-at),new SourceSpan(origin+at,origin+m.Index-1)));
                var span=new SourceSpan(origin+m.Index,origin+m.Index+m.Length-1);
                string name=m.Groups[2].Value.Trim(), label=m.Groups[3].Success ? m.Groups[3].Value.Trim() : null;
                BitmapImage image=null;
                if (m.Groups[1].Value=="!" && IsImageFile(name) && resolveWiki!=null) {
                    var path=resolveWiki(name); if (path!=null) image=LoadImage(path);
                }
                if (image!=null) {
                    target.Add(new InlineUIContainer(new Image { Source=image, MaxWidth=print ? 470 : 540, MaxHeight=print ? 240 : 330,
                        StretchDirection=StretchDirection.DownOnly, Stretch=Stretch.Uniform, ToolTip=label ?? name }));
                } else {
                    string shown=label ?? (name.StartsWith("#") ? name.Substring(1) : name.Replace("#"," › "));
                    var h=Link("wiki:"+name); h.ToolTip=name; h.Inlines.Add(SourceRun(shown,span)); target.Add(h);
                }
                at=m.Index+m.Length;
            }
            if (at<joined.Length) target.Add(SourceRun(joined.Substring(at),new SourceSpan(origin+at,origin+joined.Length-1)));
            return last;
        }
        static bool IsImageFile(string path) {
            return new[]{".png",".jpg",".jpeg",".bmp",".gif",".tif",".tiff"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase);
        }
        Hyperlink Link(string url) {
            var h=new Hyperlink { Foreground=Green, ToolTip=url };
            h.Click+=delegate { if (!Editing && OpenLink!=null) OpenLink(url); };
            return h;
        }
        // Resolves a relative or local absolute path from a document. Network paths and
        // symbolic links are refused: opening \\host\share makes Windows send the user's
        // credentials to that host, and a link inside the folder could point there.
        internal static string LocalPath(string baseDir, string url) {
            if (baseDir==null || String.IsNullOrWhiteSpace(url) || baseDir.StartsWith(@"\\")) return null;
            try {
                string relative;
                Uri uri;
                if (url.StartsWith("file:",StringComparison.OrdinalIgnoreCase)) {
                    if (!Uri.TryCreate(url,UriKind.Absolute,out uri) || !uri.IsFile || uri.IsUnc) return null;
                    relative=uri.LocalPath;
                } else {
                    relative=Uri.UnescapeDataString(url.Split('?','#')[0]).Replace('/',Path.DirectorySeparatorChar);
                    bool drive=relative.Length>=3 && Char.IsLetter(relative[0]) && relative[1]==':' && relative[2]==Path.DirectorySeparatorChar;
                    if (relative.StartsWith(@"\\") || (relative.Contains(":") && !drive)) return null;
                }
                var root=Path.GetFullPath(baseDir);
                if (relative.StartsWith(@"\") && !relative.StartsWith(@"\\")) relative=Path.GetPathRoot(root)+relative.TrimStart('\\');
                var path=Path.GetFullPath(Path.Combine(root,relative));
                if (path.StartsWith(@"\\")) return null;
                for (string p=path; Path.GetDirectoryName(p)!=null; p=Path.GetDirectoryName(p)) if (IsLink(p)) return null;
                return path;
            } catch (Exception e) { if (e is OutOfMemoryException) throw; return null; }
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        struct FindData {
            public uint Attributes; public long Created, Accessed, Written; public uint SizeHigh, SizeLow, ReparseTag, Reserved;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr,SizeConst=14)] public string ShortName;
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
        static extern IntPtr FindFirstFileW(string name,out FindData data);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool FindClose(IntPtr handle);
        // True for symbolic links and junctions. Other reparse points, such as
        // OneDrive files and folders that are kept online, are ordinary content.
        internal static bool IsLink(string path) {
            if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0) return false;
            FindData data;
            var handle=FindFirstFileW(path.TrimEnd(Path.DirectorySeparatorChar),out data);
            if (handle==new IntPtr(-1)) return true;
            FindClose(handle);
            return data.ReparseTag==0xA000000C || data.ReparseTag==0xA0000003;
        }
        BitmapImage LocalImage(string url) {
            var path=LocalPath(file.PathName==null ? null : Path.GetDirectoryName(file.PathName),url);
            return path==null ? null : LoadImage(path);
        }
        static BitmapImage LoadImage(string path) {
            if (!IsImageFile(path)) return null;
            try {
                using (var stream=File.OpenRead(path)) { if (stream.Length>32*1024*1024) return null; return ReadImage(stream,1024); }
            } catch (Exception e) { if (e is OutOfMemoryException) throw; return null; }
        }
        static BitmapImage ReadImage(Stream stream, int width) {
            var frame=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None).Frames[0];
            if (frame.PixelWidth<1 || frame.PixelHeight<1 || (long)frame.PixelWidth*frame.PixelHeight>64000000)
                throw new InvalidDataException("Слишком большое изображение.");
            int decodeWidth=Math.Max(1,(int)Math.Min(Math.Min(width,frame.PixelWidth),4096.0*frame.PixelWidth/frame.PixelHeight));
            stream.Position=0;
            var result=new BitmapImage(); result.BeginInit(); result.CacheOption=BitmapCacheOption.OnLoad;
            result.DecodePixelWidth=decodeWidth; result.StreamSource=stream; result.EndInit(); result.Freeze(); return result;
        }
    }
}
