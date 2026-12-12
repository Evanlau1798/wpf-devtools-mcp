using System.Windows;
using System.Windows.Controls;

[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]

namespace WpfDevTools.Tests.Unit;

public sealed class TriggerThemeButton : Button
{
    static TriggerThemeButton() => DefaultStyleKeyProperty.OverrideMetadata(typeof(TriggerThemeButton),
        new FrameworkPropertyMetadata(typeof(TriggerThemeButton)));
}
