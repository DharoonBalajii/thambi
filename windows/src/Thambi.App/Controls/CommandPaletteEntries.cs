using Thambi.App.Pages;
using Thambi.Core.Drawing;
using Thambi.Core.Library;
using Thambi.Core.Study;
using Thambi.Platform.Windows.Hosting;

namespace Thambi.App.Controls;

/// <summary>
/// Everything Ctrl + K can find by name, and what each does (paletteItems in MainWindow.swift).
/// Nothing here asks the AI: a quiz opens its set-up, and a skill is put in the question box.
/// </summary>
internal static class CommandPaletteEntries
{
    /// <summary>Notes are filed under this subject. It is not one to ask about.</summary>
    private const string NotesSubject = "Notes";

    private static ThambiHost Host => App.Host;

    public static List<PaletteEntry> All()
    {
        var entries = new List<PaletteEntry>();
        void Add(PaletteGroup group, string title, Action run, string detail = "", string keywords = "") => entries.Add(new PaletteEntry(group, title, run, detail, keywords));
        void AddAction(string title, string keywords, Action run, string detail = "") => Add(PaletteGroup.Actions, title, run, detail, keywords);

        foreach (var (title, tag) in App.Main.Places) AddAction(title, "", () => App.Main.Open(tag));
        AddAction("What leaves this PC", "privacy private mode network sent", () => App.Main.Open("leaves"));
        AddAction("Add materials", "import upload file pdf", () => App.Main.Open("library"));
        AddAction("New conversation", "chat clear ask", () =>
        {
            Host.Chat.StartNew();
            App.Main.Open("ask");
        });
        AddAction("Review cards", "flashcards due", () => App.Main.Open("practice", new StartReview(Host.Chat.Subject)));
        AddAction("Start a quiz", "test practice", () => App.Main.Open("practice", new StartQuiz(Host.Chat.Subject)));
        AddAction("Explain a topic back", "teach", () =>
        {
            Host.Practice.StartTeachBack("", Host.Chat.Subject);
            App.Main.Open("practice");
        });
        AddAction("Focus for 25 minutes", "pomodoro timer", () =>
        {
            Host.Focus.Start(25, Host.Chat.Subject);
            App.Main.Open("today");
        });
        foreach (var subject in Host.Library.Subjects.Where(subject => subject != NotesSubject))
        {
            AddAction($"Ask in {subject}", subject, () =>
            {
                Host.Chat.Subject = subject;
                App.Main.Open("ask");
            });
        }
        foreach (var model in DrawingRules.ModelCatalogue) AddAction(model.Title, "3d model " + model.Id, () => ShowModel(model.Id), "3D model");
        foreach (var skill in Host.Skills.Skills)
        {
            AddAction(skill.Name, "skill prompt",
                () => App.Main.Open("ask", new AskAbout(skill.NeedsTopic ? $"/{skill.Name} " : skill.Filled(null, Host.Chat.Subject))), "Skill");
        }

        foreach (var material in Host.Library.Materials)
        {
            if (material.Kind == MaterialKind.Note) Add(PaletteGroup.Notes, material.Title, () => App.Main.Open("notes", new OpenNote(material.SourcePath)));
            else Add(PaletteGroup.Materials, material.Title, () => App.Main.Open("source", new OpenSource(material.Id, null, "")), material.Subject);
        }
        foreach (var conversation in Host.Conversations.Conversations)
            Add(PaletteGroup.Conversations, conversation.Title, () => App.Main.Open("ask", new OpenConversation(conversation.Id)), conversation.Subject ?? "");
        foreach (var card in Host.Practice.Cards())
            Add(PaletteGroup.Cards, card.Front, () => App.Main.Open("practice", new StartReview(card.Subject)), card.Back);
        return entries;
    }

    /// <summary>A passage in the materials, shown by the words around what was typed.</summary>
    public static PaletteEntry Passage(string query, StudySource source) =>
        new(PaletteGroup.Passages, StudyPalette.Snippet(query, source.Text), () => OpenPassage(source), source.PlaceLabel);

    private static void OpenPassage(StudySource source)
    {
        // It may have been taken out of the library meanwhile.
        if (Host.Library.Materials.FirstOrDefault(material => material.Id == source.MaterialId) is not { } material) return;
        if (material.Kind == MaterialKind.Note) App.Main.Open("notes", new OpenNote(material.SourcePath));
        else App.Main.Open("source", new OpenSource(source.MaterialId, source.Page, source.Text));
    }

    private static void ShowModel(string id)
    {
        if (DrawingParser.Parse($"type: model\nmodel: {id}") is { } drawing) Host.Drawings.Show(drawing, buildsUp: false);
    }
}
