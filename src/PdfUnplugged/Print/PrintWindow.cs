using Avalonia.Controls;
using PdfUnplugged.Core;

namespace PdfUnplugged.Print;

sealed class PrintWindow : Window
{
    public PrintWindow(PdfDoc doc, int currentPage)
    {
        Title = "Print";
        Width = 400; Height = 200;
    }

    internal void ApplySnapshotSetting(string s) { }
}
