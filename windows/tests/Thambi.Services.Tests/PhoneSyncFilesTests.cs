using SkiaSharp;
using Thambi.Core.Sync;
using Thambi.Services.Cloud;
using UglyToad.PdfPig;

namespace Thambi.Services.Tests;

internal static class TestPictures
{
    /// <summary>White, with a red corner.</summary>
    /// <param name="isTurned">The camera was held sideways: the picture says that it has to be turned to be upright.</param>
    public static byte[] Jpeg(int width, int height, bool isTurned = false, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        for (var x = 0; x < width / 2; x++)
            for (var y = 0; y < height / 2; y++) bitmap.SetPixel(x, y, SKColors.Red);
        using var image = SKImage.FromBitmap(bitmap);
        var bytes = image.Encode(format, 90).ToArray();
        if (!isTurned) return bytes;
        // What a camera writes: an Exif part with one entry, orientation (0x0112) = 6.
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, 0x45, 0x78, 0x69, 0x66, 0x00, 0x00, 0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
            0x00, 0x01, 0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        return [.. bytes[..2], .. exif, .. bytes[2..]];
    }
}

/// <summary>The Notes folder as sync reads and changes it: a note is replaced whole or not at all, and nothing is written over by accident.</summary>
public class PhoneSyncNotesTests
{
    private static readonly HashSet<string> Nothing = [];

    private sealed class Folder : IDisposable
    {
        private readonly TempFolder _folder = new();

        public Folder()
        {
            Directory.CreateDirectory(_folder.File("Notes"));
            Directory.CreateDirectory(_folder.File("Bin"));
            Notes = Open();
        }

        public PhoneSyncNotes Notes { get; }
        public string Root => _folder.File("Notes");
        public PhoneSyncNotes Open() => new(Root, path => File.Move(path, Path.Combine(_folder.File("Bin"), Path.GetFileName(path))));
        public string File_(string name) => Path.Combine(Root, name);
        public void Write(string name, string text) => File.WriteAllText(File_(name), text);
        public string? Text(string name) => Names.Contains(name) ? File.ReadAllText(File_(name)) : null;
        public IReadOnlyList<string> Names => In(Root);
        public IReadOnlyList<string> InTheBin => In(_folder.File("Bin"));
        public IReadOnlyList<SyncNote>? Read(params string[] known) => Notes.Read(known.ToHashSet(StringComparer.OrdinalIgnoreCase), _ => false);
        private static IReadOnlyList<string> In(string folder) => Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal).ToList();
        public void Dispose() => _folder.Dispose();
    }

    [Fact]
    public void OnlyRealNotes_AreRead()
    {
        using var folder = new Folder();
        Assert.Empty(folder.Read()!);
        folder.Write("Cells.md", "one");
        folder.Write("other.txt", "x");
        Directory.CreateDirectory(folder.File_("Folder.md"));
        Assert.Equal(["Cells"], folder.Read()!.Select(note => note.Title));

        // Bytes that are no text. A note both sides know must not look deleted because of that.
        File.WriteAllBytes(folder.File_("Broken.md"), [0xC3, 0x28, 0xC3]);
        Assert.Equal(["Cells"], folder.Read("Cells")!.Select(note => note.Title));
        Assert.Null(folder.Read("Broken"));
        // Notepad's other two ways to save a text.
        File.WriteAllText(folder.File_("Broken.md"), "அலகு", System.Text.Encoding.Unicode);
        File.WriteAllText(folder.File_("Cells.md"), "one", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.Equal(["அலகு", "one"], folder.Read("Broken")!.Select(note => note.Text));
    }

    [Fact]
    public void ANoteThatCanNotBeOpened_IsNotADeletedOne()
    {
        using var folder = new Folder();
        folder.Write("Cells.md", "one");
        using (new FileStream(folder.File_("Cells.md"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(folder.Read("Cells"));
            Assert.Empty(folder.Read()!);
        }
        Assert.Single(folder.Read("Cells")!);
        Directory.Delete(folder.Root, recursive: true);
        Assert.False(folder.Notes.Exists);
        Assert.Null(folder.Read("Cells"));
        Assert.Empty(folder.Read()!);
    }

    [Fact]
    public void TheNoteBeingEdited_IsAskedForByItsWholePath()
    {
        using var folder = new Folder();
        folder.Write("Cells.md", "one");
        folder.Write("Heaps.md", "two");
        var notes = folder.Notes.Read(Nothing, path => path == folder.File_("Heaps.md"))!;
        Assert.Equal([false, true], notes.Select(note => note.IsBeingEdited));
    }

    [Fact]
    public void NotesAreWritten_RenamedCopiedAndMovedToTheBin()
    {
        using var folder = new Folder();
        folder.Write("Cells.md", "one");
        folder.Read();
        var names = folder.Notes.Perform(
        [
            new SyncAction.WriteNote("Heaps", "new", null),
            new SyncAction.WriteNote("Cell walls", "two", "Cells"),
            new SyncAction.KeepCopy("Cells (copy)", "one"),
        ]);
        Assert.Empty(names);
        Assert.Equal(["Cell walls.md", "Cells (copy).md", "Heaps.md"], folder.Names);
        Assert.Equal(("two", "one", "new"), (folder.Text("Cell walls.md"), folder.Text("Cells (copy).md"), folder.Text("Heaps.md")));
        Assert.Equal([("Heaps.md", null), ("Cell walls.md", "Cells.md"), ("Cells (copy).md", null)], folder.Notes.Changes.Written);

        folder.Read();
        folder.Notes.Perform([new SyncAction.WriteNote("heaps", "small", "Heaps"), new SyncAction.TrashNote("Cells (copy)"), new SyncAction.WriteNote("Blank", "", null)]);
        Assert.Equal(["Blank.md", "Cell walls.md", "heaps.md"], folder.Names);
        Assert.Equal(["Cells (copy).md"], folder.InTheBin);
        Assert.Equal(["Cells (copy).md"], folder.Notes.Changes.Removed);
        // It keeps its heading, and says the same to the phone.
        Assert.Equal("# Blank\n\n", folder.Text("Blank.md"));
        Assert.Equal(SyncNotes.Hash(SyncNotes.Document("Blank", "")), SyncNotes.Hash(SyncNotes.Document("Blank", folder.Text("Blank.md")!)));
    }

    [Fact]
    public void AFileOfSomethingElse_IsNeverWrittenOver()
    {
        using var folder = new Folder();
        folder.Read();
        folder.Write("Trees.md", "of another program");
        var names = folder.Notes.Perform([new SyncAction.WriteNote("Trees", "phone", null)]);
        Assert.Equal("Trees 2", names["Trees"]);
        Assert.Equal(("of another program", "phone"), (folder.Text("Trees.md"), folder.Text("Trees 2.md")));

        folder.Read();
        folder.Write("Graphs.md", "of another program");
        names = folder.Notes.Perform([new SyncAction.WriteNote("Graphs", "phone 2", "Trees 2")]);
        Assert.Equal("Trees 2", names["Graphs"]);
        Assert.Equal(("of another program", "phone 2"), (folder.Text("Graphs.md"), folder.Text("Trees 2.md")));
    }

    [Fact]
    public void ANoteThatWasWrittenMeanwhile_StaysAndNothingElseIsDone()
    {
        using var folder = new Folder();
        folder.Write("Heaps.md", "one");
        folder.Read();
        folder.Write("Heaps.md", "written just now");
        Assert.Throws<PhoneSyncChangedMeanwhile>(() => { folder.Notes.Perform([new SyncAction.WriteNote("New", "x", null), new SyncAction.WriteNote("Heaps", "phone", "Heaps")]); });
        Assert.Throws<PhoneSyncChangedMeanwhile>(() => { folder.Notes.Perform([new SyncAction.TrashNote("Heaps")]); });
        Assert.Equal(["Heaps.md"], folder.Names);
        Assert.Equal("written just now", folder.Text("Heaps.md"));
        Assert.Empty(folder.InTheBin);

        folder.Read();
        using (new FileStream(folder.File_("Heaps.md"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<PhoneSyncChangedMeanwhile>(() => { folder.Notes.Perform([new SyncAction.WriteNote("Heaps", "phone", "Heaps")]); });
        Assert.Equal(["Heaps.md"], folder.Names);
    }

    [Fact]
    public void ATitleThatLeadsOutOfTheFolder_IsRefused()
    {
        using var folder = new Folder();
        folder.Read();
        Assert.Throws<IOException>(() => { folder.Notes.Perform([new SyncAction.WriteNote("../outside", "x", null)]); });
        Assert.Empty(folder.Names);
        Assert.False(File.Exists(folder.File_("../outside.md")));
    }

    [Fact]
    public void WhatAStoppedRunLeftBehind_IsClearedAway()
    {
        using var folder = new Folder();
        folder.Write(".thambi-sync-old", "x");
        folder.Write("Cells.md", "one");
        folder.Open();
        Assert.Equal(["Cells.md"], folder.Names);
    }
}

/// <summary>Scanned pages from the phone. They came over the network, so nothing about them is believed.</summary>
public class PhoneSyncScanTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static (int Width, int Height) Size(PdfDocument pdf, int page) => ((int)Math.Round(pdf.GetPage(page).Width), (int)Math.Round(pdf.GetPage(page).Height));
    private static int Find(byte[] all, byte[] part) => new ReadOnlySpan<byte>(all).IndexOf(new ReadOnlySpan<byte>(part));

    [Fact]
    public void EachPicture_BecomesAPageOfItsShape()
    {
        using var pdf = PdfDocument.Open(PhoneSyncScan.Pdf([TestPictures.Jpeg(500, 800), TestPictures.Jpeg(800, 500), TestPictures.Jpeg(800, 500, isTurned: true)])!);
        Assert.Equal(3, pdf.NumberOfPages);
        // As large as a sheet of paper: upright, on its side, and turned upright.
        Assert.Equal((526, 842), Size(pdf, 1));
        Assert.Equal((842, 526), Size(pdf, 2));
        Assert.Equal((526, 842), Size(pdf, 3));
    }

    [Fact]
    public void ThePhonesOwnPicture_IsInThePdf()
    {
        var jpeg = TestPictures.Jpeg(600, 800);
        Assert.True(Find(PhoneSyncScan.Pdf([jpeg])!, jpeg[^200..]) > 0);
    }

    [Fact]
    public void AnythingButAWholeJpegOfASensibleSize_IsNoScan()
    {
        var good = TestPictures.Jpeg(600, 800);
        Assert.Null(PhoneSyncScan.Pdf([]));
        Assert.Null(PhoneSyncScan.Pdf([[]]));
        Assert.Null(PhoneSyncScan.Pdf([good, [0xFF, 0xD8, 0xFF, 0xE0]]));
        Assert.Null(PhoneSyncScan.Pdf([TestPictures.Jpeg(600, 800, format: SKEncodedImageFormat.Png)]));
        Assert.Null(PhoneSyncScan.Pdf([good[..(good.Length / 2)]]));
        Assert.Null(PhoneSyncScan.Pdf([TestPictures.Jpeg(8, 8)]));
        // The size a JPEG says it has is in its frame header: FF C0, length, 8 bits, height, width.
        var huge = good.ToArray();
        var frame = Find(huge, [0xFF, 0xC0]);
        Assert.True(frame > 0);
        huge.AsSpan(frame + 5, 4).Fill(0xFF);
        Assert.Null(PhoneSyncScan.Pdf([huge]));
    }

    [Fact]
    public void AScan_StaysInItsOwnFolder()
    {
        using var folder = new TempFolder();
        var scan = new SyncScan(Id, "Unit 3: heaps/../x", null, [TestPictures.Jpeg(60, 80)]);
        var file = PhoneSyncScan.FileFor(scan, folder.Path);
        Assert.Equal(folder.File(Id), Path.GetDirectoryName(Path.GetFullPath(file)));
        Assert.Equal(PhoneSyncScanResult.Kept, PhoneSyncScan.Write(scan, file));
        Assert.Equal(PhoneSyncScanResult.Kept, PhoneSyncScan.Write(scan, file));
        Assert.Single(Directory.GetFiles(folder.File(Id)));
        Assert.Equal(PhoneSyncScanResult.Unreadable, PhoneSyncScan.Write(scan with { Pages = [[]] }, file));
        // A disk that refuses is not a bad scan.
        Assert.Equal(PhoneSyncScanResult.NotSaved, PhoneSyncScan.Write(scan, Path.Combine(file, "x.pdf")));
    }
}
