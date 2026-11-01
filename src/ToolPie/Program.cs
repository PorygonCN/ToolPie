using System;
using Microsoft.UI.Xaml;
using WinRT;

namespace ToolPie;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ => { var app = new App(); });
    }
}
