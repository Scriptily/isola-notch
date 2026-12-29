namespace Isola.Services.Voice;

/// <summary>
/// How things are put in one language. Several ways where it comes up often, taken in turn: the same sentence for
/// every notification is what makes a voice sound like a machine. They avoid saying "he" or "she", and hold for a
/// group's name as well as for a person's.
/// </summary>
internal sealed record Phrases
{
    /// <summary>{0} the app: when only that is told.</summary>
    public string[] Sent;
    /// <summary>{0} who wrote, {1} the app.</summary>
    public string[] Chat;
    /// <summary>{0} who, {1} the app, {2} the message.</summary>
    public string[] Says;
    /// <summary>{0} who, {1} the channel or group, {2} the app.</summary>
    public string Channel;
    /// <summary>{0} who sent a text to the phone; <see cref="TextSays"/> with {1} the message.</summary>
    public string[] Text, TextSays;
    /// <summary>{0} who sent an email.</summary>
    public string[] Mail;
    /// <summary>{0} who, writing again soon after.</summary>
    public string Again;
    /// <summary>A message from a number that isn't saved: the number itself says nothing, digit by digit.</summary>
    public string Stranger;
    /// <summary>{0} who, {1} the app, where it may be a message, a post or a like.</summary>
    public string New;
    /// <summary>{0} the app, {1} its title. The first of them suits any title.</summary>
    public string[] Plain;
    /// <summary>{0} who's calling, {1} the app; a number with no name to it, or nobody it says; one whose name isn't to be said, or can't be.</summary>
    public string Call, CallOn, CallUnknown, CallSomeone;
    /// <summary>{0} the timer's minutes, {1} the same with their word; without them <see cref="TimerUp"/>.</summary>
    public string TimerOf, TimerUp;
    /// <summary>{0} what to remember.</summary>
    public string[] Reminder; public string ReminderBare;
    /// <summary>{0} the event, {1} in how long.</summary>
    public string EventIn, EventNow, EventBare;
    public string[] Break; public string BreakOver;
    /// <summary>{0} the percent left.</summary>
    public string Battery;
    /// <summary>{0} the agent.</summary>
    public string AgentWaits, AgentDone;
    /// <summary>One minute, and {0} of them, as they follow "in".</summary>
    public string Minute, Minutes;

    static readonly Dictionary<string, Phrases> all = new()
    {
        ["en"] = new()
        {
            Sent = new[] { "{0} sent you a notification.", "Something new from {0}.", "You've got a notification from {0}." },
            Chat = new[] { "{0} just messaged you on {1}.", "New message from {0} on {1}.", "You've got a message from {0} on {1}." },
            Says = new[] { "{0} on {1} says: {2}", "{0} just messaged you on {1}. {2}" }, Channel = "{0} wrote in {1} on {2}.",
            Text = new[] { "New text from {0}.", "{0} just texted you.", "You've got a text from {0}." }, TextSays = new[] { "{0} says: {1}", "{0} just texted you. {1}" },
            Mail = new[] { "New email from {0}.", "{0} sent you an email.", "You've got mail from {0}." }, Again = "Another message from {0}.",
            New = "New from {0} on {1}.", Plain = new[] { "From {0}: {1}", "{0} says: {1}", "{0} has news: {1}" },
            Call = "{0} is calling.", CallOn = "{0} is calling on {1}.", Stranger = "New message from an unknown number.", CallUnknown = "Unknown caller.", CallSomeone = "Someone's calling you.",
            TimerOf = "Time's up! Your {0} minute timer is done.", TimerUp = "Time's up! Your timer is done.",
            Reminder = new[] { "Reminder: {0}", "Don't forget: {0}" }, ReminderBare = "You have a reminder.",
            EventIn = "{0} starts in {1}.", EventNow = "{0} is starting now.", EventBare = "You have an event coming up.",
            Break = new[] { "Nice work. Time for a break.", "That's a session done. Go stretch your legs.", "Good focus. Take a breather." }, BreakOver = "Break's over. Ready for the next one?",
            Battery = "Your battery's at {0} percent. Time to plug in.", AgentWaits = "{0} is waiting for you.", AgentDone = "{0} is done.", Minute = "one minute", Minutes = "{0} minutes",
        },
        ["de"] = new()
        {
            Sent = new[] { "{0} hat dir eine Benachrichtigung geschickt.", "Es gibt etwas Neues von {0}." },
            Chat = new[] { "{0} hat dir über {1} geschrieben.", "Neue Nachricht von {0} über {1}." },
            Says = new[] { "{0} schreibt über {1}: {2}", "Neue Nachricht von {0} über {1}. {2}" }, Channel = "{0} hat über {2} in {1} geschrieben.",
            Text = new[] { "Neue SMS von {0}.", "{0} hat dir geschrieben." }, TextSays = new[] { "{0} schreibt: {1}", "Neue SMS von {0}. {1}" },
            Mail = new[] { "Neue E-Mail von {0}.", "{0} hat dir eine E-Mail geschickt." }, Again = "Noch eine Nachricht von {0}.",
            New = "Neues von {0} auf {1}.", Plain = new[] { "Von {0}: {1}", "{0} meldet: {1}", "Neues von {0}: {1}" },
            Call = "{0} ruft an.", CallOn = "{0} ruft über {1} an.", Stranger = "Neue Nachricht von einer unbekannten Nummer.", CallUnknown = "Unbekannter Anrufer.", CallSomeone = "Jemand ruft dich an.",
            TimerOf = "Die Zeit ist um! Dein {0}-Minuten-Timer ist fertig.", TimerUp = "Die Zeit ist um! Dein Timer ist fertig.",
            Reminder = new[] { "Erinnerung: {0}", "Nicht vergessen: {0}" }, ReminderBare = "Du hast eine Erinnerung.",
            EventIn = "{0} beginnt in {1}.", EventNow = "{0} beginnt jetzt.", EventBare = "Gleich beginnt ein Termin.",
            Break = new[] { "Gut gemacht. Zeit für eine Pause.", "Wieder eine Runde geschafft. Vertritt dir die Beine." }, BreakOver = "Die Pause ist vorbei. Bereit für die nächste Runde?",
            Battery = "Dein Akku ist bei {0} Prozent. Zeit zum Aufladen.", AgentWaits = "{0} wartet auf dich.", AgentDone = "{0} ist fertig.", Minute = "einer Minute", Minutes = "{0} Minuten",
        },
        ["es"] = new()
        {
            Sent = new[] { "{0} te ha enviado una notificación.", "Hay algo nuevo de {0}." },
            Chat = new[] { "{0} te ha escrito en {1}.", "Nuevo mensaje de {0} en {1}." },
            Says = new[] { "{0} dice en {1}: {2}", "Nuevo mensaje de {0} en {1}. {2}" }, Channel = "{0} ha escrito en {1}, en {2}.",
            Text = new[] { "Nuevo mensaje de {0}.", "{0} te ha escrito." }, TextSays = new[] { "{0} dice: {1}", "{0} te ha escrito. {1}" },
            Mail = new[] { "Nuevo correo de {0}.", "{0} te ha enviado un correo." }, Again = "Otro mensaje de {0}.",
            New = "Novedades de {0} en {1}.", Plain = new[] { "De {0}: {1}", "{0} avisa: {1}", "Novedades de {0}: {1}" },
            Call = "Te llama {0}.", CallOn = "Te llama {0} por {1}.", Stranger = "Nuevo mensaje de un número desconocido.", CallUnknown = "Llamada de un número desconocido.", CallSomeone = "Alguien te está llamando.",
            TimerOf = "¡Se acabó el tiempo! Tu temporizador de {1} ha terminado.", TimerUp = "¡Se acabó el tiempo! Tu temporizador ha terminado.",
            Reminder = new[] { "Recordatorio: {0}", "No lo olvides: {0}" }, ReminderBare = "Tienes un recordatorio.",
            EventIn = "{0} empieza en {1}.", EventNow = "{0} empieza ahora.", EventBare = "Tienes un evento dentro de poco.",
            Break = new[] { "Buen trabajo. Hora de descansar.", "Una sesión menos. Estira las piernas." }, BreakOver = "Se acabó el descanso. ¿Vamos con la siguiente?",
            Battery = "Te queda un {0} por ciento de batería. Es hora de cargar.", AgentWaits = "{0} te está esperando.", AgentDone = "{0} ha terminado.", Minute = "un minuto", Minutes = "{0} minutos",
        },
        ["fr"] = new()
        {
            Sent = new[] { "{0} vous a envoyé une notification.", "Il y a du nouveau sur {0}." },
            Chat = new[] { "{0} vous a écrit sur {1}.", "Nouveau message sur {1}, signé {0}." },
            Says = new[] { "{0} vous dit sur {1} : {2}", "{0} vous a écrit sur {1}. {2}" }, Channel = "{0} a écrit dans {1}, sur {2}.",
            Text = new[] { "{0} vous a envoyé un SMS.", "Nouveau SMS, signé {0}." }, TextSays = new[] { "{0} vous dit : {1}", "{0} vous a envoyé un SMS. {1}" },
            Mail = new[] { "{0} vous a envoyé un e-mail.", "Nouvel e-mail, signé {0}." }, Again = "{0} vous a encore écrit.",
            New = "Du nouveau de {0} sur {1}.", Plain = new[] { "Sur {0} : {1}", "{0} vous signale : {1}", "Du nouveau sur {0} : {1}" },
            Call = "{0} vous appelle.", CallOn = "{0} vous appelle sur {1}.", Stranger = "Nouveau message d'un numéro inconnu.", CallUnknown = "Appel d'un numéro inconnu.", CallSomeone = "Quelqu'un vous appelle.",
            TimerOf = "C'est l'heure ! Votre minuteur de {1} est terminé.", TimerUp = "C'est l'heure ! Votre minuteur est terminé.",
            Reminder = new[] { "Rappel : {0}", "N'oubliez pas : {0}" }, ReminderBare = "Vous avez un rappel.",
            EventIn = "{0} commence dans {1}.", EventNow = "{0} commence maintenant.", EventBare = "Vous avez bientôt un événement.",
            Break = new[] { "Beau travail. C'est l'heure de la pause.", "Encore une session de faite. Allez vous dégourdir les jambes." }, BreakOver = "La pause est finie. On continue ?",
            Battery = "Il reste {0} pour cent de batterie. Pensez à brancher.", AgentWaits = "{0} vous attend.", AgentDone = "{0} a terminé.", Minute = "une minute", Minutes = "{0} minutes",
        },
        ["hi"] = new()
        {
            Sent = new[] { "{0} ने आपको एक सूचना भेजी है।", "{0} पर कुछ नया है।" },
            Chat = new[] { "{1} पर {0} का नया संदेश।", "{0} ने आपको {1} पर संदेश भेजा है।" },
            Says = new[] { "{1} पर {0} का संदेश: {2}", "{0} ने आपको {1} पर संदेश भेजा है। {2}" }, Channel = "{2} पर {1} में {0} का संदेश।",
            Text = new[] { "{0} का नया संदेश।", "{0} ने आपको संदेश भेजा है।" }, TextSays = new[] { "{0} का संदेश: {1}", "{0} ने आपको संदेश भेजा है। {1}" },
            Mail = new[] { "{0} का नया ईमेल।", "{0} ने आपको ईमेल भेजा है।" }, Again = "{0} का एक और संदेश।",
            New = "{1} पर {0} की ओर से कुछ नया।", Plain = new[] { "{0} से: {1}", "{0} की सूचना: {1}", "{0} पर नया: {1}" },
            Call = "{0} का कॉल आ रहा है।", CallOn = "{1} पर {0} का कॉल आ रहा है।", Stranger = "अनजान नंबर से नया संदेश।", CallUnknown = "अनजान नंबर से कॉल।", CallSomeone = "आपको कोई कॉल कर रहा है।",
            TimerOf = "समय पूरा हुआ! आपका {1} का टाइमर खत्म हो गया है।", TimerUp = "समय पूरा हुआ! आपका टाइमर खत्म हो गया है।",
            Reminder = new[] { "याद रखें: {0}", "भूलिएगा नहीं: {0}" }, ReminderBare = "आपके लिए एक रिमाइंडर है।",
            EventIn = "{0} {1} में शुरू होगा।", EventNow = "{0} अब शुरू हो रहा है।", EventBare = "आपका एक कार्यक्रम शुरू होने वाला है।",
            Break = new[] { "बहुत बढ़िया। अब थोड़ा आराम कीजिए।", "एक और सत्र पूरा हुआ। थोड़ा टहल लीजिए।" }, BreakOver = "आराम का समय खत्म। अगले सत्र के लिए तैयार हैं?",
            Battery = "बैटरी {0} प्रतिशत बची है। चार्जर लगा लीजिए।", AgentWaits = "{0} को आपका इंतज़ार है।", AgentDone = "{0} का काम पूरा हो गया है।", Minute = "एक मिनट", Minutes = "{0} मिनट",
        },
        ["it"] = new()
        {
            Sent = new[] { "{0} ti ha inviato una notifica.", "C'è qualcosa di nuovo da {0}." },
            Chat = new[] { "{0} ti ha scritto su {1}.", "Nuovo messaggio da {0} su {1}." },
            Says = new[] { "{0} dice su {1}: {2}", "Nuovo messaggio da {0} su {1}. {2}" }, Channel = "{0} ha scritto in {1}, su {2}.",
            Text = new[] { "Nuovo messaggio da {0}.", "{0} ti ha scritto." }, TextSays = new[] { "{0} dice: {1}", "{0} ti ha scritto. {1}" },
            Mail = new[] { "Nuova email da {0}.", "{0} ti ha inviato un'email." }, Again = "Un altro messaggio da {0}.",
            New = "Novità da {0} su {1}.", Plain = new[] { "Da {0}: {1}", "{0} segnala: {1}", "Novità da {0}: {1}" },
            Call = "Ti chiama {0}.", CallOn = "Ti chiama {0} su {1}.", Stranger = "Nuovo messaggio da un numero sconosciuto.", CallUnknown = "Chiamata da un numero sconosciuto.", CallSomeone = "Qualcuno ti sta chiamando.",
            TimerOf = "Tempo scaduto! Il tuo timer di {1} è finito.", TimerUp = "Tempo scaduto! Il tuo timer è finito.",
            Reminder = new[] { "Promemoria: {0}", "Non dimenticare: {0}" }, ReminderBare = "Hai un promemoria.",
            EventIn = "{0} inizia tra {1}.", EventNow = "{0} inizia adesso.", EventBare = "Hai un evento tra poco.",
            Break = new[] { "Ottimo lavoro. È ora di una pausa.", "Un'altra sessione finita. Sgranchisciti le gambe." }, BreakOver = "La pausa è finita. Pronti per la prossima?",
            Battery = "La batteria è al {0} per cento. È ora di caricare.", AgentWaits = "{0} ti aspetta.", AgentDone = "{0} ha finito.", Minute = "un minuto", Minutes = "{0} minuti",
        },
        ["pt"] = new()
        {
            Sent = new[] { "{0} enviou uma notificação para você.", "Tem novidade de {0}." },
            Chat = new[] { "{0} te mandou mensagem no {1}.", "Nova mensagem de {0} no {1}." },
            Says = new[] { "{0} diz no {1}: {2}", "Nova mensagem de {0} no {1}. {2}" }, Channel = "{0} escreveu em {1}, no {2}.",
            Text = new[] { "Nova mensagem de {0}.", "{0} te mandou uma mensagem." }, TextSays = new[] { "{0} diz: {1}", "{0} te mandou uma mensagem. {1}" },
            Mail = new[] { "Novo e-mail de {0}.", "{0} te mandou um e-mail." }, Again = "Mais uma mensagem de {0}.",
            New = "Novidades de {0} no {1}.", Plain = new[] { "De {0}: {1}", "{0} avisa: {1}", "Novidade de {0}: {1}" },
            Call = "{0} está ligando.", CallOn = "{0} está ligando pelo {1}.", Stranger = "Nova mensagem de um número desconhecido.", CallUnknown = "Chamada de um número desconhecido.", CallSomeone = "Alguém está ligando para você.",
            TimerOf = "O tempo acabou! Seu timer de {1} terminou.", TimerUp = "O tempo acabou! Seu timer terminou.",
            Reminder = new[] { "Lembrete: {0}", "Não se esqueça: {0}" }, ReminderBare = "Você tem um lembrete.",
            EventIn = "{0} começa em {1}.", EventNow = "{0} começa agora.", EventBare = "Você tem um evento daqui a pouco.",
            Break = new[] { "Bom trabalho. Hora de uma pausa.", "Mais uma sessão concluída. Vá esticar as pernas." }, BreakOver = "A pausa acabou. Vamos para a próxima?",
            Battery = "A bateria está em {0} por cento. Hora de carregar.", AgentWaits = "{0} está esperando por você.", AgentDone = "{0} terminou.", Minute = "um minuto", Minutes = "{0} minutos",
        },
        ["ru"] = new()
        {
            Sent = new[] { "{0}: новое уведомление.", "Есть новости от {0}." },
            Chat = new[] { "Вам пишет {0} в {1}.", "Новое сообщение в {1}. Пишет {0}." },
            Says = new[] { "{0} пишет в {1}: {2}", "Новое сообщение в {1}. Пишет {0}. {2}" }, Channel = "{0} пишет в {1}, {2}.",
            Text = new[] { "Вам пишет {0}.", "Новое сообщение. Пишет {0}." }, TextSays = new[] { "{0} пишет: {1}", "Вам пишет {0}. {1}" },
            Mail = new[] { "Новое письмо. Отправитель: {0}.", "Вам письмо. Отправитель: {0}." }, Again = "{0} пишет снова.",
            New = "Новое от {0} в {1}.", Plain = new[] { "{0} сообщает: {1}", "Новое в {0}: {1}" },
            Call = "Вам звонит {0}.", CallOn = "Вам звонит {0} в {1}.", Stranger = "Новое сообщение с неизвестного номера.", CallUnknown = "Неизвестный номер.", CallSomeone = "Вам кто-то звонит.",
            TimerOf = "Время вышло! Таймер на {1} сработал.", TimerUp = "Время вышло! Таймер сработал.",
            Reminder = new[] { "Напоминание: {0}", "Не забудьте: {0}" }, ReminderBare = "У вас напоминание.",
            EventIn = "{0}: начало через {1}.", EventNow = "{0}: начало сейчас.", EventBare = "Скоро начнётся событие.",
            Break = new[] { "Отличная работа. Пора отдохнуть.", "Ещё один подход позади. Разомнитесь немного." }, BreakOver = "Перерыв окончен. Продолжим?",
            Battery = "Осталось {0} процентов заряда. Пора подключить зарядку.", AgentWaits = "{0} ждёт вас.", AgentDone = "{0}: всё готово.", Minute = "одну минуту", Minutes = "{0} минут",
        },
    };

    public static Phrases In(string language) => all[language];

    /// <summary>"5 minutes" as it follows "in". Russian counts them three ways.</summary>
    public string Lasting(int minutes, string language) => minutes == 1 ? Minute
        : language == "ru" && minutes % 100 is not (>= 11 and <= 14) && minutes % 10 is >= 1 and <= 4 ? $"{minutes} {(minutes % 10 == 1 ? "минуту" : "минуты")}"
        : string.Format(Minutes, minutes);
}
