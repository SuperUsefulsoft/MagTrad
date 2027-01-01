using System;
using System.IO;
using ImageTranslate;

/// <summary>The small program that Chrome or Edge starts for the add-on. It has no window.</summary>
static class HostProgram
{
    static void Main()
    {
        Stream input = Console.OpenStandardInput(), output = Console.OpenStandardOutput();
        Console.SetOut(TextWriter.Null); // anything else on the output would break the connection
        var images = new WebImages(new WindowsOcr(), Translators.For, Path.Combine(WebImages.DataFolder, "websites"), GraphicsCard.Shared);
        new BrowserHost(input, output, images, Settings.Load, BrowserSetup.MarkSeen).Run();
    }
}
