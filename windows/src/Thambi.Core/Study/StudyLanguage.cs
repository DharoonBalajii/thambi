namespace Thambi.Core.Study;

/// <summary>
/// The language Thambi answers in (StudyLanguage.swift). Many students think in Tamil, Hindi or
/// another Indian language and study from English textbooks, so by default Thambi answers in the
/// language of the question and keeps technical terms in English, which is how exams are written.
/// Saved in settings.json under the Mac's own names ("sameAsQuestion", "tamil").
/// </summary>
public enum StudyLanguage
{
    SameAsQuestion,
    English,
    Tamil,
    Hindi,
    Telugu,
    Kannada,
    Malayalam,
    Bengali,
    Marathi,
    Tanglish,
    Hinglish,
}

public static class StudyLanguageRules
{
    /// <summary>In the order the menu shows them.</summary>
    public static readonly IReadOnlyList<StudyLanguage> All = Enum.GetValues<StudyLanguage>();

    public static string Title(this StudyLanguage language) => language switch
    {
        StudyLanguage.SameAsQuestion => "Same as my question",
        StudyLanguage.English => "English",
        StudyLanguage.Tamil => "Tamil (தமிழ்)",
        StudyLanguage.Hindi => "Hindi (हिन्दी)",
        StudyLanguage.Telugu => "Telugu (తెలుగు)",
        StudyLanguage.Kannada => "Kannada (ಕನ್ನಡ)",
        StudyLanguage.Malayalam => "Malayalam (മലയാളം)",
        StudyLanguage.Bengali => "Bengali (বাংলা)",
        StudyLanguage.Marathi => "Marathi (मराठी)",
        StudyLanguage.Tanglish => "Tamil and English mixed",
        StudyLanguage.Hinglish => "Hindi and English mixed",
        _ => "Same as my question",
    };

    private static string PromptName(StudyLanguage language) => language switch
    {
        StudyLanguage.Tamil => "tamil, in tamil script",
        StudyLanguage.Hindi => "hindi, in devanagari script",
        StudyLanguage.Telugu => "telugu, in telugu script",
        StudyLanguage.Kannada => "kannada, in kannada script",
        StudyLanguage.Malayalam => "malayalam, in malayalam script",
        StudyLanguage.Bengali => "bengali, in bengali script",
        StudyLanguage.Marathi => "marathi, in devanagari script",
        StudyLanguage.Tanglish => "tanglish: everyday tamil written in english letters, mixed with english the way chennai college students talk",
        StudyLanguage.Hinglish => "hinglish: everyday hindi written in english letters, mixed with english the way college students talk",
        _ => "english",
    };

    /// <summary>
    /// Added to a system prompt. <paramref name="answeringStudent"/> is false for material Thambi
    /// makes on its own (quiz questions, cards), where there is no question whose language could be followed.
    /// </summary>
    public static string Instruction(this StudyLanguage language, bool answeringStudent) => language switch
    {
        StudyLanguage.SameAsQuestion => answeringStudent
            ? "\n- reply in the language and script the student wrote in (tamil, hindi, tanglish, english or any other). keep technical terms in english, the way exams write them."
            : "",
        StudyLanguage.English => "\n- reply in english.",
        _ => $"\n- write in {PromptName(language)}. keep technical terms, formulas and code in english, with the english term in brackets the first time if you translate it.",
    };

    /// <summary>
    /// True when the text is mostly written in an Indian script (Devanagari through Malayalam,
    /// U+0900 to U+0D7F), which English notes can't be searched with directly.
    /// </summary>
    public static bool IsMostlyIndianScript(string text)
    {
        int indian = 0, latin = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is >= 0x0900 and <= 0x0D7F) indian++;
            else if (rune.Value is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')) latin++;
        }
        return indian >= 3 && indian > latin;
    }

    /// <summary>
    /// A question in Tamil or Devanagari script can't be matched against English notes word by word,
    /// so it is first turned into English search words (one tiny AI call, well under ₹0.01).
    /// </summary>
    public static readonly string SearchTranslationPrompt = """
        turn the student's question into english search words for their english study notes: the subject terms only, 3 to 10 words, no sentence, nothing else.
        """.ReplaceLineEndings("\n");
}
