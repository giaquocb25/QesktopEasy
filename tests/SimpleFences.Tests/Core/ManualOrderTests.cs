using SimpleFences.Core.Geometry;
using SimpleFences.Core.Items;
using SimpleFences.Core.Models;

namespace SimpleFences.Tests.Core;

/// <summary>Dragging icons inside a box to arrange them.</summary>
public sealed class ManualOrderTests
{
    private static readonly string[] Abcde = ["a", "b", "c", "d", "e"];

    [Theory]
    [InlineData(new[] { "d" }, 0, "d,a,b,c,e")]
    [InlineData(new[] { "a" }, 5, "b,c,d,e,a")]
    [InlineData(new[] { "a" }, 3, "b,c,a,d,e")]
    [InlineData(new[] { "e" }, 1, "a,e,b,c,d")]
    [InlineData(new[] { "b" }, 1, "a,b,c,d,e")]
    [InlineData(new[] { "b" }, 2, "a,b,c,d,e")]
    [InlineData(new[] { "d", "b" }, 0, "b,d,a,c,e")]
    [InlineData(new[] { "a", "e" }, 3, "b,c,a,e,d")]
    [InlineData(new[] { "new.txt" }, 2, "a,b,new.txt,c,d,e")]
    [InlineData(new[] { "C" }, 0, "c,a,b,d,e")]
    public void Move_PutsItemsIntoTheGap(string[] moving, int gap, string expected)
    {
        Assert.Equal(expected, string.Join(",", ManualOrder.Move(Abcde, moving, gap)));
    }

    [Fact]
    public void Move_ClampsTheGapAndIgnoresDuplicates()
    {
        Assert.Equal("a,b,c,d,e", string.Join(",", ManualOrder.Move(Abcde, ["a"], -4)));
        Assert.Equal("b,c,d,e,a", string.Join(",", ManualOrder.Move(Abcde, ["a", "A"], 99)));
    }

    [Fact]
    public void Sanitize_KeepsPlainFileNamesOnce()
    {
        var clean = ManualOrder.Sanitize(["a.lnk", "", null, "  ", "A.LNK", @"..\evil.lnk", "x/y", "..", "Ảnh.png"]);
        Assert.Equal(["a.lnk", "Ảnh.png"], clean);
    }

    // Two rows of three 80x100 tiles, then a last row with one tile.
    private static readonly TileBounds[] Grid =
    [
        new(0, 0, 80, 100), new(80, 0, 80, 100), new(160, 0, 80, 100),
        new(0, 100, 80, 100), new(80, 100, 80, 100), new(160, 100, 80, 100),
        new(0, 200, 80, 100),
    ];

    [Theory]
    [InlineData(10, 50, 0, 0)]      // left half of the first tile
    [InlineData(70, 50, 1, 80)]     // right half of the first tile → before the second
    [InlineData(230, 50, 3, 240)]   // right half of the last tile of row 1 → end of that row
    [InlineData(300, 50, 3, 240)]   // beyond the row's right end
    [InlineData(100, 150, 4, 80)]   // left half of the middle tile of row 2
    [InlineData(10, 250, 6, 0)]     // last row
    [InlineData(50, 250, 7, 80)]    // right half of the very last tile
    [InlineData(120, 420, 7, 80)]   // empty space below every row → after the last item
    [InlineData(110, -30, 1, 80)]   // above the first row counts as the first row
    public void FindInsertion_PicksTheNearestGap(double x, double y, int index, double markerX)
    {
        var point = ManualOrder.FindInsertion(Grid, x, y);
        Assert.Equal(index, point.Index);
        Assert.Equal(markerX, point.MarkerX);
    }

    [Fact]
    public void FindInsertion_MarkerSpansTheRow()
    {
        var point = ManualOrder.FindInsertion(Grid, 100, 150);
        Assert.Equal(100, point.MarkerY);
        Assert.Equal(100, point.MarkerHeight);
        Assert.Equal(0, ManualOrder.FindInsertion([], 10, 10).Index);
    }

    private static BoxItem Item(string name, bool dir = false) => new($@"C:\b\{name}", name, dir, new DateTime(2026, 1, 1), 0);

    [Fact]
    public void Sorter_FollowsTheManualOrder_NewItemsLastByName_FoldersNotForcedFirst()
    {
        var items = new[] { Item("zeta.txt"), Item("Folder", dir: true), Item("b.lnk"), Item("new 10.txt"), Item("new 2.txt") };
        var sorted = ItemSorter.Sort(items, new SortSpec(SortField.Manual, false), manualOrder: ["B.LNK", "zeta.txt", "gone.txt", "Folder"]);
        Assert.Equal(["b.lnk", "zeta.txt", "Folder", "new 2.txt", "new 10.txt"], sorted.Select(i => i.FileName));
    }

    [Fact]
    public void Validator_CleansItemOrder_AndNeverUsesManualAsTheDefaultSort()
    {
        var config = new AppConfig();
        var box = BoxModel.Create("A", new PixelRect(0, 0, 300, 200));
        box.Sort = new SortSpec(SortField.Manual, false);
        box.ItemOrder = ["a.txt", "A.TXT", @"..\x", ""];
        config.Boxes.Add(box);
        config.Settings.DefaultSort = new SortSpec(SortField.Manual, false);
        config.Settings.Language = "xx";

        ConfigValidator.Normalize(config);

        Assert.Equal(["a.txt"], box.ItemOrder);
        Assert.Equal(SortField.Manual, box.Sort!.Field);
        Assert.Equal(SortField.Name, config.Settings.DefaultSort.Field);
        Assert.Equal("vi", config.Settings.Language);
        Assert.Equal(["a.txt"], box.Clone().ItemOrder);
    }
}
