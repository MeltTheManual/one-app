using System.Windows;

[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,
    ResourceDictionaryLocation.SourceAssembly)]

// The local checks exercise the lyrics parser and window directly.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("OneApp.RecoveryTests")]
