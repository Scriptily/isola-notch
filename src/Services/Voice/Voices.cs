using System.Runtime.InteropServices;

namespace Isola.Services.Voice;

/// <summary>A voice there is: its key names its file and its sample.</summary>
public sealed record VoiceInfo(string Language, string Key, string Name, string About);

/// <summary>Every voice of Kitten TTS 2 Nano, and the lines Isola says in each language.</summary>
public static partial class Voices
{
    /// <param name="Sent">When only the app is named, or the rest would take too long.</param>
    /// <param name="Unreadable">For a text in a language no chosen voice speaks.</param>
    /// <param name="AnApp">In place of an app's name that can't be said either.</param>
    /// <param name="More">For several that came while it was speaking; <paramref name="MoreFrom"/> when they're all one app's.</param>
    public sealed record Lines(string Id, string Name, string Sent, string Unreadable, string AnApp, string More, string MoreFrom);

    public static readonly Lines[] Languages =
    {
        new("en", "English", "{0} sent you a notification.", "{0} sent a notification I can't read.", "An app", "{0} more notifications.", "{0} more notifications from {1}."),
        new("de", "German", "{0} hat dir eine Benachrichtigung geschickt.", "{0} hat eine Benachrichtigung geschickt, die ich nicht lesen kann.", "Eine App", "Weitere {0} Benachrichtigungen.", "Weitere {0} Benachrichtigungen von {1}."),
        new("es", "Spanish", "{0} te ha enviado una notificación.", "{0} ha enviado una notificación que no puedo leer.", "Una aplicación", "{0} notificaciones más.", "{0} notificaciones más de {1}."),
        new("fr", "French", "{0} vous a envoyé une notification.", "{0} a envoyé une notification que je ne peux pas lire.", "Une application", "{0} autres notifications.", "{0} autres notifications de {1}."),
        new("hi", "Hindi", "{0} ने आपको एक सूचना भेजी है।", "{0} ने एक सूचना भेजी है, जो मुझसे पढ़ी नहीं जा रही।", "एक ऐप", "{0} और सूचनाएँ।", "{1} से {0} और सूचनाएँ।"),
        new("it", "Italian", "{0} ti ha inviato una notifica.", "{0} ha inviato una notifica che non riesco a leggere.", "Un'app", "Altre {0} notifiche.", "Altre {0} notifiche da {1}."),
        new("pt", "Portuguese", "{0} enviou uma notificação para você.", "{0} enviou uma notificação que não consigo ler.", "Um aplicativo", "Mais {0} notificações.", "Mais {0} notificações de {1}."),
        new("ru", "Russian", "{0}: новое уведомление.", "{0}: уведомление, которое я не могу прочитать.", "Приложение", "Новых уведомлений: {0}.", "{1}, новых уведомлений: {0}."),
    };

    public static readonly VoiceInfo[] All =
    {
        new("en", "serena", "Serena", "Gentle woman"), new("en", "grace", "Grace", "Soothing woman"), new("en", "iris", "Iris", "Hushed woman"),
        new("en", "eleanor", "Eleanor", "Serious woman"), new("en", "martha", "Martha", "Weathered woman"), new("en", "edith", "Edith", "Older woman"),
        new("en", "danny", "Danny", "Cheerful man"), new("en", "max", "Max", "Energetic man"), new("en", "vincent", "Vincent", "Hushed man"), new("en", "otis", "Otis", "Deep man"),
        new("de", "anna", "Anna", "Woman"), new("de", "mia", "Mia", "Woman"), new("de", "lukas", "Lukas", "Man"), new("de", "paul", "Paul", "Man"),
        new("es", "sofia", "Sofia", "Woman"), new("es", "elena", "Elena", "Woman"), new("es", "pablo", "Pablo", "Man"), new("es", "mateo", "Mateo", "Man"),
        new("fr", "juliette", "Juliette", "Woman"), new("fr", "gabriel", "Gabriel", "Man"), new("fr", "nicolas", "Nicolas", "Man"),
        new("hi", "priya", "Priya", "Woman"), new("hi", "ananya", "Ananya", "Woman"), new("hi", "arjun", "Arjun", "Man"), new("hi", "vikram", "Vikram", "Man"),
        new("it", "francesca", "Francesca", "Woman"), new("it", "alessandro", "Alessandro", "Man"), new("it", "giorgio", "Giorgio", "Man"), new("it", "davide", "Davide", "Man"),
        new("pt", "juliana", "Juliana", "Woman"), new("pt", "larissa", "Larissa", "Woman"), new("pt", "gustavo", "Gustavo", "Man"), new("pt", "caio", "Caio", "Man"),
        new("ru", "olga", "Olga", "Woman"), new("ru", "tatiana", "Tatiana", "Woman"), new("ru", "sergei", "Sergei", "Man"), new("ru", "alexei", "Alexei", "Man"),
    };

    public static VoiceInfo Of(string key) => All.FirstOrDefault(v => v.Key == key);
    public static Lines In(string language) => Languages.First(l => l.Id == language);

    /// <summary>The voices picked, one for each language, without any this version doesn't know. Never none: English's first.</summary>
    public static List<VoiceInfo> Picked(IEnumerable<string> keys)
    {
        var l = (keys ?? Enumerable.Empty<string>()).Select(Of).Where(v => v != null).DistinctBy(v => v.Language).ToList();
        if (l.Count == 0) l.Add(All[0]);
        return l;
    }

    [LibraryImport("kernel32.dll")] private static partial ushort GetUserDefaultUILanguage();
    /// <summary>The language Windows itself is in, when it's one there are voices for.</summary>
    public static string WindowsLanguage() => (GetUserDefaultUILanguage() & 0x3FF) switch { 9 => "en", 7 => "de", 10 => "es", 12 => "fr", 57 => "hi", 16 => "it", 22 => "pt", 25 => "ru", _ => null };

    /// <summary>The voice to begin with: one in Windows' own language when there is one.</summary>
    public static string First(string windowsLanguage) =>
        (All.FirstOrDefault(v => windowsLanguage != null && windowsLanguage.StartsWith(v.Language, StringComparison.OrdinalIgnoreCase)) ?? All[0]).Key;
}
