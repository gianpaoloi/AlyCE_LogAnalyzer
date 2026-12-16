using LogAnalyzer.Services.Ai;

namespace LogAnalyzer.Services.Storage;

/// <summary>
/// The start-up step for the built-in text. It brings the database's copy of the interface translations and the AI
/// prompts up to this version, then makes the app read them from there. If the database cannot be used, nothing
/// changes: the copies compiled into the app stay in use, so the interface and the AI still work.
/// </summary>
public static class BuiltInText
{
    /// <summary>Call once, at start-up, before the interface or an AI request reads any text.</summary>
    public static void Apply(AppDatabase db)
    {
        try
        {
            var texts = new TextResourceRepository(db);
            texts.Sync(TextResourceRepository.UiScope, LanguageCatalog.EmbeddedRows());
            LanguageCatalog.UseStoredText(texts.Load(TextResourceRepository.UiScope));

            var prompts = new AiPromptRepository(db);
            prompts.Sync(AiPrompts.DefaultRows());
            AiPrompts.UseStored(prompts.Load());
        }
        catch (Exception)
        {
            // The database is not usable: the compiled-in copies remain in effect.
        }
    }
}
