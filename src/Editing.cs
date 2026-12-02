using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Markdig.Syntax;

namespace Folio {
    internal sealed partial class Workspace {
        TextBox editor;
        int editStart,editLength;
        string initialEdit, prefix="";
        readonly List<string> inlineUndo=new List<string>();

        int PrepareTarget(int start) {
            if (editor!=null) {
                if (editStart<start) start+=DocumentFile.Normalize(editor.Text).Length+prefix.Length-editLength;
                EndEdit(true,true);
            }
            if (mode!=1) SetMode(1);
            return start;
        }
        TextBox CreateEditor(int start,int length,string before) {
            editStart=start; editLength=length; prefix=before;
            initialEdit=doc.Text.Substring(start,length);
            var box=new TextBox { Text=initialEdit.Replace("\n","\r\n"),AcceptsReturn=true,AcceptsTab=true,TextWrapping=TextWrapping.Wrap,
                MinWidth=36,MinHeight=24,MaxWidth=Math.Max(140,reader.ActualWidth-page.Document.PagePadding.Left-page.Document.PagePadding.Right-45),
                BorderBrush=Palette.Current["Accent"],BorderThickness=new Thickness(0,0,0,1),Background=Palette.Current["Wash"],
                Padding=new Thickness(1),Foreground=Palette.Current["Ink"],CaretBrush=Palette.Current["Ink"],VerticalContentAlignment=VerticalAlignment.Center };
            editor=box;
            box.TextChanged+=delegate { QueueStatus(); };
            // An explicit menu, so that opening it is recognised below: the menu takes
            // keyboard focus, and treating that as leaving the field removed the field
            // and left the menu without a target.
            var menu=new ContextMenu { PlacementTarget=box };
            foreach (var command in new[]{ApplicationCommands.Cut,ApplicationCommands.Copy,ApplicationCommands.Paste}) {
                menu.Items.Add(new MenuItem { Command=command,CommandTarget=box,Header=command==ApplicationCommands.Cut ? "Вырезать" : command==ApplicationCommands.Copy ? "Копировать" : "Вставить",
                    InputGestureText=command==ApplicationCommands.Cut ? "Ctrl+X" : command==ApplicationCommands.Copy ? "Ctrl+C" : "Ctrl+V" });
            }
            menu.Items.Add(new MenuItem { Command=ApplicationCommands.SelectAll,CommandTarget=box,Header="Выделить всё",InputGestureText="Ctrl+A" });
            menu.Items.Add(new Separator());
            var apply=new MenuItem { Header="Применить правку",InputGestureText="Ctrl+Enter" };
            apply.Click+=delegate { if (editor==box) EndEdit(true,true); };
            var cancel=new MenuItem { Header="Отменить правку",InputGestureText="Esc" };
            cancel.Click+=delegate { if (editor==box) EndEdit(false,true); };
            menu.Items.Add(apply); menu.Items.Add(cancel);
            box.ContextMenu=menu;
            Action leaveIfAway=delegate {
                window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                    if (editor==box && !box.IsKeyboardFocusWithin && !menu.IsOpen && window.IsActive) EndEdit(true,true);
                }));
            };
            box.LostKeyboardFocus+=delegate { leaveIfAway(); };
            // Focus normally returns to the field when the menu closes; if the user
            // clicked elsewhere instead, finish the edit as for any other click away.
            menu.Closed+=delegate { leaveIfAway(); };
            Get<TextBlock>("EditHint").Text="Ctrl+Enter — применить правку   ·   Esc — отменить";
            return box;
        }
        void FocusEditor(TextBox box) {
            window.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate {
                if (box!=editor) return; box.BringIntoView(); box.Focus();
                var pos=Mouse.GetPosition(box);
                int index=box.GetCharacterIndexFromPoint(pos,true);
                box.CaretIndex=index<0 ? box.Text.Length : index;
            }));
        }
        void StartRun(Run old,SourceSpan original) {
            int start=PrepareTarget(original.Start);
            Run run;
            if (!page.TextRuns.TryGetValue(start,out run)) return;
            var span=(SourceSpan)run.Tag;
            if (span.Start<0 || span.End>=doc.Text.Length) return;
            var box=CreateEditor(span.Start,span.Length,"");
            box.FontFamily=run.FontFamily; box.FontSize=run.FontSize; box.FontWeight=run.FontWeight; box.FontStyle=run.FontStyle;
            var host=new InlineUIContainer(box) { BaselineAlignment=BaselineAlignment.Center };
            var parent=run.Parent as Paragraph;
            InlineCollection inlines=parent!=null ? parent.Inlines : ((Span)run.Parent).Inlines;
            inlines.InsertBefore(run,host); inlines.Remove(run); FocusEditor(box);
        }
        void StartBlock(Section old,SourceSpan original) {
            int start=PrepareTarget(original.Start);
            Section section;
            if (!page.Sections.TryGetValue(start,out section)) return;
            var span=(SourceSpan)section.Tag;
            if (span.Start<0 || span.End>=doc.Text.Length) return;
            var box=CreateEditor(span.Start,span.Length,"");
            box.FontFamily=MarkdownPage.Mono; box.FontSize=fontSize*zoom/100.0*.9; box.Padding=new Thickness(9);
            section.Blocks.Clear(); section.Blocks.Add(new BlockUIContainer(box));
            FocusEditor(box);
        }
        void AddParagraph() {
            EndEdit(true,true);
            string gap=doc.Text.Length==0 || doc.Text.EndsWith("\n\n") ? "" : doc.Text.EndsWith("\n") ? "\n" : "\n\n";
            var box=CreateEditor(doc.Text.Length,0,gap);
            box.FontFamily=serif ? MarkdownPage.Serif : MarkdownPage.Sans; box.FontSize=fontSize*zoom/100.0;
            page.Document.Blocks.Add(new BlockUIContainer(box)); FocusEditor(box);
        }
        void EndEdit(bool commit,bool render) {
            if (editor==null) return;
            var box=editor; editor=null;
            string replacement=DocumentFile.Normalize(box.Text);
            if (commit && replacement!=initialEdit) {
                if (inlineUndo.Count>=50) inlineUndo.RemoveAt(0);
                inlineUndo.Add(doc.Text);
                doc.Text=doc.Text.Remove(editStart,editLength).Insert(editStart,prefix+replacement);
            }
            prefix=""; DefaultHint();
            if (render && mode!=2) Render(true);
            Status();
        }
        void UndoInline() {
            int last=inlineUndo.Count-1;
            doc.Text=inlineUndo[last]; inlineUndo.RemoveAt(last); Render(true); Status();
        }
    }
}
