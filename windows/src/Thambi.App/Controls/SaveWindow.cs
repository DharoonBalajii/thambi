using Thambi.Core.Notes;
using Windows.Storage.Pickers;

namespace Thambi.App.Controls;

/// <summary>A file for the student to take along: Windows' own save window, and then the writing, off the page's thread.</summary>
internal static class SaveWindow
{
    /// <param name="title">Becomes the file name, without anything a disk refuses.</param>
    /// <param name="kind">What the save window calls such files.</param>
    /// <param name="ending">With its dot.</param>
    /// <returns>What to say afterwards. Null when the student changed their mind.</returns>
    public static async Task<string?> SaveAsync(string title, string kind, string ending, Func<Task<byte[]>> contents)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = NoteFileRules.FileName(title) };
            picker.FileTypeChoices.Add(kind, [ending]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Main));
            if (await picker.PickSaveFileAsync() is not { } file) return null;
            await Task.Run(async () => File.WriteAllBytes(file.Path, await contents()));
            return "Saved a copy.";
        }
        catch (Exception error)
        {
            App.Host.Log.Warn($"A copy could not be written: {error.GetType().Name}");
            return "Couldn't save the file. Try another folder.";
        }
    }
}
