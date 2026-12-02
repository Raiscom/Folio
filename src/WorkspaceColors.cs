using System;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Folio {
    // Light, dark and the user's own colours; the choice is kept in settings.ini.
    internal sealed partial class Workspace {
        // "plain" is the light or dark mode to return to from the own colours.
        string theme="light", plain="light";
        ColorSet ownColors;
        DispatcherTimer recolor;

        void LoadColors() {
            theme=settings.Get("theme","light"); if (theme!="dark" && theme!="custom") theme="light";
            plain=theme!="custom" ? theme : settings.Get("theme.plain","light")=="dark" ? "dark" : "light";
            ownColors=new ColorSet { Page=Opaque(settings.Get("theme.page",null)) ?? Palette.Parse(Palette.DefaultPage).Value,
                Text=Opaque(settings.Get("theme.text",null)),Side=Opaque(settings.Get("theme.side",null)) };
            // Laying out a long document again is slow, so while a colour is being dragged
            // the window follows at once and the page a moment later.
            recolor=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(120) };
            recolor.Tick+=delegate { Guard(RecolorPage); };
            Palette.Use(ThemePalette()); ThemeButtons();
        }
        static Color? Opaque(string text) {
            var c=Palette.Parse(text); return c==null ? (Color?)null : Color.FromRgb(c.Value.R,c.Value.G,c.Value.B);
        }
        Palette ThemePalette() { return theme=="dark" ? Palette.Dark : theme=="custom" ? ownColors.ToPalette() : Palette.Light; }
        void RecolorPage() {
            recolor.Stop(); if (doc==null) return;
            EndEdit(true,false); if (mode!=2) Render(true);
        }
        void SetTheme(string value) {
            theme=value; settings.Set("theme",theme);
            if (theme!="custom") { plain=theme; settings.Set("theme.plain",plain); }
            Palette.Use(ThemePalette()); ThemeButtons(); RecolorPage();
        }
        // One button for light and dark; from the own colours it goes back to the last of the two.
        string NextTheme() { return theme=="custom" ? plain : theme=="dark" ? "light" : "dark"; }
        void SwitchTheme() { SetTheme(NextTheme()); }
        void ThemeButtons() {
            var toggle=Get<Button>("ThemeSwitch"); var own=Get<Button>("ThemeCustom"); bool on=theme=="custom";
            toggle.ToolTip=NextTheme()=="dark" ? "Включить тёмный режим" : "Включить светлый режим";
            own.ToolTip=on ? "Свои цвета включены: изменить" : "Свои цвета";
            AutomationProperties.SetName(toggle,(string)toggle.ToolTip); AutomationProperties.SetName(own,(string)own.ToolTip);
            if (on) own.SetResourceReference(Control.BackgroundProperty,"Segment"); else own.Background=Brushes.Transparent;
            if (on) own.SetResourceReference(Control.BorderBrushProperty,"Rule"); else own.BorderBrush=Brushes.Transparent;
        }
        void CustomColors() {
            EndEdit(true,true);
            var chosen=ColorDialog.Show(window,ownColors,Preview);
            recolor.Stop();
            if (chosen==null) { Palette.Use(ThemePalette()); RecolorPage(); return; }
            ownColors=chosen.Value;
            settings.Set("theme.page",Palette.ToHex(ownColors.Page));
            settings.Set("theme.text",ownColors.Text==null ? "auto" : Palette.ToHex(ownColors.Text.Value));
            settings.Set("theme.side",ownColors.Side==null ? "auto" : Palette.ToHex(ownColors.Side.Value));
            SetTheme("custom");
        }
        void Preview(ColorSet colors) {
            Palette.Use(colors.ToPalette());
            // Not restarted while already waiting, so the page keeps up during a long drag.
            if (!recolor.IsEnabled) recolor.Start();
        }
    }
}
