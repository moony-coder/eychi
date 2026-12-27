using System.IO.Compression;
using System.Text;
using System.Security;
namespace Eychi.Services;

internal static class Xml
{
    /// <summary>Safe XML text: drops characters XML cannot hold, escapes the rest.</summary>
    public static string Esc(string? s) =>
        SecurityElement.Escape(new string((s ?? "").Where(c => System.Xml.XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray())) ?? "";

    public static void Part(ZipArchive zip, string name, string xml)
    {
        if (zip.Mode == ZipArchiveMode.Update) zip.GetEntry(name)?.Delete();
        using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write(xml);
    }

    public static string Read(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name) ?? throw new InvalidDataException("Missing part: " + name);
        using var r = new StreamReader(e.Open(), Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>Runs a file writer; if it fails halfway, the broken half-file is removed.</summary>
    public static string Guard(string path, Func<string, string> write)
    {
        try { return write(path); }
        catch { try { File.Delete(path); } catch { } throw; }
    }

    public const string Decl = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    public const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public const string PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
}
