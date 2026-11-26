using SimpleFences.Core.FileOps;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.Core;

/// <summary>Box folders carry the box name (desktop.ini) for Explorer and Open/Save dialogs, invisibly for the app.</summary>
public sealed class FolderLabelTests : IDisposable
{
    private readonly TempDir _temp = new();

    public void Dispose()
    {
        foreach (var dir in Directory.EnumerateDirectories(_temp.Path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(dir, FileAttributes.Directory);
        }

        _temp.Dispose();
    }

    [Fact]
    public void LabelShowsTheBoxNameAndIsNotABoxItem()
    {
        var (storage, box, folder) = NewBox("Tài liệu");
        File.WriteAllText(Path.Combine(folder, "a.txt"), "x");

        Assert.True(storage.WriteFolderLabel(box));

        string ini = Path.Combine(folder, BoxFolderScanner.FolderLabelFileName);
        Assert.Contains("LocalizedResourceName=Tài liệu", File.ReadAllText(ini));
        Assert.True(File.GetAttributes(ini).HasFlag(FileAttributes.System));
        Assert.True(new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReadOnly));
        Assert.Equal(["a.txt"], BoxFolderScanner.Scan(folder).Select(i => i.FileName));
        Assert.Equal(["a.txt"], BoxFolderScanner.Scan(folder, includeHidden: true).Select(i => i.FileName)); // never restored to the Desktop
    }

    [Fact]
    public void RenameRewritesTheLabel()
    {
        var (storage, box, folder) = NewBox("Cũ");
        storage.WriteFolderLabel(box);
        box.Name = "Mới\r\nx";

        Assert.True(storage.WriteFolderLabel(box));
        Assert.Contains("LocalizedResourceName=Mớix\r\n", File.ReadAllText(Path.Combine(folder, BoxFolderScanner.FolderLabelFileName)));
    }

    [Fact]
    public void LabelDoesNotKeepAnEmptyBoxAliveOrMakeItAnOrphan()
    {
        var (storage, box, folder) = NewBox("Trống");
        storage.WriteFolderLabel(box);

        Assert.False(storage.HasContent(box));
        Assert.Empty(storage.FindOrphanFolders([]));
        Assert.True(storage.TryRemoveEmptyFolder(box));
        Assert.False(Directory.Exists(folder));
    }

    private (BoxStorage Storage, BoxModel Box, string Folder) NewBox(string name)
    {
        var storage = new BoxStorage(_temp.Dir("Desktop"), "Qesktop Easy");
        storage.EnsureRoot("r");
        var box = BoxModel.Create(name, new(0, 0, 300, 200));
        return (storage, box, storage.EnsureBoxFolder(box));
    }
}
