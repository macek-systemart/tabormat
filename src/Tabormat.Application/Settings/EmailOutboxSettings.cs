namespace Tabormat.Application.Settings;

public class EmailOutboxSettings
{
    public const string SectionName = "EmailOutbox";

    /// <summary>Jak často dispatcher kontroluje outbox, když ho nikdo nevzbudí (nová zpráva ho budí hned).</summary>
    public int PollIntervalSeconds { get; set; } = 5;

    /// <summary>Kolik zpráv dispatcher zpracuje (odešle, odloží nebo označí jako selhanou) v jednom průchodu.</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>Strop exponenciálního odkladu dalšího pokusu po selhání odeslání.</summary>
    public int MaxRetryDelaySeconds { get; set; } = 300;

    /// <summary>
    /// Po tolika neúspěšných pokusech se zpráva označí jako mrtvá (DeadAt) a dál se nezkouší. S odkladem 2, 4, … 256 s a pak 300 s
    /// je to zhruba dvě hodiny: výpadek SMTP serveru kratší než to žádný e-mail neztratí, delší skončí jako neodeslaný.
    /// Pokus odložený jističem vlastního SMTP serveru pořadatele se nepočítá. Nečitelná zpráva a odmítnutý příjemce jsou mrtvé hned.
    /// </summary>
    public int MaxAttempts { get; set; } = 30;

    /// <summary>
    /// Jak dlouho drží dispatcher zprávu zabranou při odesílání (lease). Neodeslaná zpráva s prošlým leasem (proces zhasl) se odešle znovu,
    /// takže musí být delší než <see cref="SendTimeoutSeconds"/>; jinak by ji mohl odeslat druhý dispatcher dřív, než první skončí.
    /// </summary>
    public int LeaseSeconds { get; set; } = 300;

    /// <summary>Strop doby jednoho odeslání; SMTP klienti mají vlastní, kratší časové limity, tohle je záchrana, aby zpráva nedržela lease donekonečna.</summary>
    public int SendTimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// Nejkratší stáří sady příloh, kterou už žádná zpráva nepotřebuje, než ji dispatcher smaže. Hromadný e-mail
    /// ukládá zprávy pro příjemce postupně a dispatcher mezitím odesílá první z nich; sada bez zpráv tak může
    /// ještě dostat další. Požadavek trvá sekundy, rezerva je velká.
    /// </summary>
    public int AttachmentSetGraceMinutes { get; set; } = 60;
}
