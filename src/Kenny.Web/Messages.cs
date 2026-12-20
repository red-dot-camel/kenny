using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Core.Rules;
using Kenny.Core.Settings;

namespace Kenny.Web;

/// <summary>
/// UI text for the codes that services in Kenny.Core return. Kept in one place so that
/// a later localisation only touches Kenny.Web (AGENTS.md).
/// </summary>
public static class Messages
{
    public static string For(SignInOutcome outcome) => outcome switch
    {
        SignInOutcome.SignedIn => "Signed in.",
        SignInOutcome.Incomplete => "Enter your username and password.",
        SignInOutcome.WrongCredentials => "Kenny did not accept this username and password.",
        SignInOutcome.TooManyAttempts => "Too many failed attempts. Try again in 15 minutes.",
        _ => outcome.ToString(),
    };

    public static string For(AccountProblem problem) => problem switch
    {
        AccountProblem.UsernameInvalid => "A username has 1 to 64 letters, digits and the characters . _ - @, and no spaces.",
        AccountProblem.UsernameTaken => "There is already an account with this username.",
        AccountProblem.DisplayNameInvalid => "The name must have 1 to 100 characters.",
        AccountProblem.PasswordTooShort => $"The password needs at least {AccountService.MinPasswordLength} characters. A few words in a row make a good one.",
        AccountProblem.PasswordTooLong => $"The password may have at most {AccountService.MaxPasswordLength} characters.",
        AccountProblem.PasswordIsUsername => "The password must not be the username.",
        AccountProblem.WrongPassword => "Your current password is not right.",
        AccountProblem.NotFound => "There is no such account.",
        AccountProblem.NotAdmin => "Only admins manage accounts.",
        AccountProblem.OwnAccount => "You cannot disable your own account or take your own admin role; another admin can.",
        _ => problem.ToString(),
    };

    public static string For(ProbeFailure failure) => failure switch
    {
        ProbeFailure.Unreachable => "Scanner not reachable.",
        ProbeFailure.Timeout => "Scanner did not answer in time.",
        ProbeFailure.InvalidResponse => "Scanner sent an answer Kenny cannot read.",
        _ => failure.ToString(),
    };

    public static string For(PresetProblem problem) => problem switch
    {
        PresetProblem.NoGlass => "This scanner has no glass.",
        PresetProblem.NoFeeder => "This scanner has no single-sided feeder.",
        PresetProblem.NoDuplexFeeder => "This scanner has no duplex feeder.",
        PresetProblem.ResolutionNotSupported => "Resolution not supported.",
        PresetProblem.ColorModeNotSupported => "Colour mode not supported.",
        PresetProblem.NoUsableFormat => "No usable file format (JPEG or PDF).",
        _ => problem.ToString(),
    };

    public static string For(ScannerStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var state = status.State switch
        {
            ScannerState.Idle => "Ready",
            ScannerState.Processing => "Busy",
            ScannerState.Stopped or ScannerState.Down => "Stopped",
            _ => "State unknown",
        };
        var feeder = status.Adf switch
        {
            AdfState.Loaded => ", paper in feeder",
            AdfState.Empty => ", feeder empty",
            AdfState.Jam => ", paper jam",
            AdfState.DoorOpen => ", feeder open",
            _ => "",
        };
        return state + feeder;
    }

    public static string For(ScanProblem problem) => problem switch
    {
        ScanProblem.Unreachable => "Scanner not reachable.",
        ScanProblem.Busy => "Scanner busy. Try again in a moment.",
        ScanProblem.NotReady => "Scanner not ready. Check its display.",
        ScanProblem.FeederEmpty => "Feeder empty. Put the sheets in and scan again.",
        ScanProblem.PaperJam => "Paper jam. The pages so far are kept; clear the jam and scan the remaining sheets.",
        ScanProblem.DoorOpen => "Feeder open. Close it and scan again.",
        ScanProblem.Aborted => "The scanner stopped the scan. The pages so far are kept.",
        ScanProblem.PageTimeout => "No page arrived in time; the scan was stopped. The pages so far are kept.",
        ScanProblem.NoPage => "The scanner delivered no page.",
        ScanProblem.Refused => "The scanner refused the scan settings.",
        ScanProblem.InvalidResponse => "Scanner sent an answer Kenny cannot read.",
        ScanProblem.Cancelled => "Scan cancelled.",
        ScanProblem.Interrupted => "Kenny restarted during the scan. The pages so far are kept.",
        ScanProblem.Error => "Something went wrong in Kenny. The log has the details.",
        _ => problem.ToString(),
    };

    public static string For(JobCommandResult result) => result switch
    {
        JobCommandResult.Accepted => "Done.",
        JobCommandResult.NotFound => "This job no longer exists.",
        JobCommandResult.UnknownScanner => "This scanner is no longer configured.",
        JobCommandResult.UnknownPreset => "This preset is no longer configured.",
        JobCommandResult.ScanRunning => "A scan is still running.",
        JobCommandResult.WrongState => "The job has moved on; this is no longer possible.",
        JobCommandResult.NoPages => "Scan at least one page first.",
        JobCommandResult.NothingToRescan => "There is no page to rescan.",
        JobCommandResult.InvalidDraft => "This job has no valid saved draft. Correct the review before accepting.",
        JobCommandResult.StaleDraft => "The draft changed in another browser. Reload the latest version before continuing.",
        JobCommandResult.FilingFailed => "Kenny could not file the document. The review is still here; try again.",
        _ => result.ToString(),
    };

    /// <summary>Why the review queue stayed on the job; null when it moved on.</summary>
    public static string? For(ReviewQueueStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.Outcome switch
        {
            ReviewQueueOutcome.Advanced => null,
            ReviewQueueOutcome.Finished => "No other review is ready. Good boy!",
            ReviewQueueOutcome.SaveFailed => "Kenny stayed here: the draft could not be saved. Your edits are still here; try again.",
            ReviewQueueOutcome.Conflict => "Kenny stayed here: the draft changed in another browser. Your edits are still here; reload the latest saved version to continue.",
            ReviewQueueOutcome.Invalid => "Kenny stayed here: fix the problems below before accepting.",
            ReviewQueueOutcome.Refused => "Kenny stayed here: " + (step.Command is { } command ? For(command) : "the job cannot be accepted now."),
            _ => step.Outcome.ToString(),
        };
    }

    public static string For(JobState state) => state switch
    {
        JobState.Scanning => "Scanning",
        JobState.Processing => "Processing",
        JobState.Review => "Ready for review",
        JobState.Done => "Done",
        JobState.Failed => "Failed",
        JobState.Cancelled => "Cancelled",
        _ => state.ToString(),
    };

    public static string For(ProcessingStep step) => step switch
    {
        ProcessingStep.Waiting => "Waiting for another job to finish processing…",
        ProcessingStep.Enhancing => "Enhancing the pages…",
        ProcessingStep.Tesseract => "Building the PDF and reading it with Tesseract…",
        ProcessingStep.MistralOcr => "Reading the PDF with Mistral OCR…",
        ProcessingStep.Analysing => "Asking Mistral for the metadata proposal…",
        _ => step.ToString(),
    };

    public static string For(ProcessingProblem problem) => problem switch
    {
        ProcessingProblem.ToolMissing => "ocrmypdf is not installed on the server.",
        ProcessingProblem.TesseractFailed => "ocrmypdf could not build the PDF. The log has the exit code.",
        ProcessingProblem.UnsupportedPageFormat => "The scanner delivered pages in a format Kenny cannot process yet.",
        ProcessingProblem.Error => "Something went wrong in Kenny. The log has the details.",
        _ => problem.ToString(),
    };

    public static string For(MistralOcrProblem problem) => problem switch
    {
        MistralOcrProblem.NoKey => "No Mistral API key: the key file is missing or empty.",
        MistralOcrProblem.Unauthorized => "Mistral refused the API key.",
        MistralOcrProblem.PaymentRequired => "The Mistral account has no credit.",
        MistralOcrProblem.RateLimited => "Mistral's rate limit was hit, even after retries.",
        MistralOcrProblem.ServerError => "Mistral had a server error, even after retries.",
        MistralOcrProblem.Unreachable => "Mistral could not be reached.",
        MistralOcrProblem.InvalidResponse => "Mistral sent an answer Kenny cannot read.",
        MistralOcrProblem.EmptyText => "Mistral OCR found no text.",
        MistralOcrProblem.DailyLimit => "Today's spending limit for Mistral is reached.",
        _ => problem.ToString(),
    };

    public static string For(OcrEngine engine) => engine switch
    {
        OcrEngine.Tesseract => "Tesseract",
        OcrEngine.Mistral => "Mistral OCR",
        OcrEngine.Compare => "both engines",
        _ => engine.ToString(),
    };

    /// <summary>US dollars as the UI shows estimates: always with a dollar sign and cents, more digits below a cent.</summary>
    public static string Usd(decimal amount) =>
        amount is > 0 and < 0.01m
            ? "$" + amount.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
            : "$" + amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    public static string For(AnalysisProblem problem) => problem switch
    {
        AnalysisProblem.NoText => "The OCR found no text, so there is no AI proposal.",
        AnalysisProblem.NoContext => "context.json is missing or invalid, so the AI step was skipped.",
        AnalysisProblem.NoKey => "No Mistral API key: the key file is missing or empty.",
        AnalysisProblem.Unauthorized => "Mistral refused the API key; the AI is unavailable.",
        AnalysisProblem.PaymentRequired => "The Mistral account has no credit; the AI is unavailable.",
        AnalysisProblem.ModelNotFound => "Mistral does not know the configured model; the AI is unavailable.",
        AnalysisProblem.RateLimited => "Mistral's rate limit was hit. Try again later.",
        AnalysisProblem.ServerError => "Mistral had a server error, even after retries.",
        AnalysisProblem.Refused => "Mistral refused the request.",
        AnalysisProblem.Unreachable => "Mistral could not be reached.",
        AnalysisProblem.InvalidReply => "The AI's reply broke the format three times.",
        AnalysisProblem.TokenLimit => "The AI's reply was cut off, even with the larger limit.",
        AnalysisProblem.DailyLimit => "Today's spending limit for Mistral is reached.",
        _ => problem.ToString(),
    };

    public static string For(ReviewStatus status) => status switch
    {
        ReviewStatus.Proposal => "No remarks",
        ReviewStatus.QuickReview => "Quick look",
        ReviewStatus.NeedsReview => "Needs review",
        _ => status.ToString(),
    };

    public static string For(ValueGrade grade) => grade switch
    {
        ValueGrade.TextMatch => "Found in text",
        ValueGrade.Review => "Check",
        ValueGrade.HeldBack => "Held back",
        ValueGrade.Manual => "Manual only",
        _ => grade.ToString(),
    };

    public static string For(ReviewReason reason) => reason switch
    {
        ReviewReason.OutsideRules => "Not an allowed value under the rules.",
        ReviewReason.MultipleValues => "Proposed with different values.",
        ReviewReason.MultipleDocuments => "Several invoice or contract numbers; values may mix documents.",
        ReviewReason.OwnSide => "This is one of your own names, not the other party.",
        ReviewReason.CheckIssuer => "No word of the name is in its quotation; check the issuer.",
        ReviewReason.CheckDateReference => "The quotation does not contain the date.",
        ReviewReason.CutOffInsteadOfPeriod => "A cut-off date where a period was expected.",
        ReviewReason.DateFormat => "Not a date in the form YYYY-MM-DD.",
        ReviewReason.CheckAmount => "The amount's digits are not in the quotation.",
        ReviewReason.CheckNumber => "The number is not in the quotation.",
        ReviewReason.NoClearCustomerNumber => "No customer number label next to the value.",
        ReviewReason.NoProductReference => "A bank or payment where a product was expected.",
        ReviewReason.CheckDepotNumber => "A depot number proposed as contract number.",
        ReviewReason.CheckPaymentDate => "The quotation does not mention a payment.",
        ReviewReason.NoTextMatch => "The quotation is not in the OCR text.",
        ReviewReason.NotAnInvoice => "An invoice field on a document that is not an invoice.",
        ReviewReason.ManualOnly => "Tax and status tags are set by hand only.",
        ReviewReason.InheritanceNotEvidenced => "No evidence of an inheritance.",
        ReviewReason.TypeMismatch => "The tag does not fit the document type.",
        ReviewReason.VehicleConflict => "Tags of vehicles that exclude each other.",
        ReviewReason.NameOnlyInText => "The name is in the text, but not in its quotation.",
        ReviewReason.TypeWithoutQuote => "Allowed type, but its quotation is not in the text.",
        ReviewReason.PeriodDerived => "Period derived from a month or year.",
        ReviewReason.LabelOnlyInText => "The customer number label is only in the surrounding text.",
        _ => reason.ToString(),
    };

    /// <summary>The label of a checked value. Field and tag names are the archive's German names.</summary>
    public static string For(ReviewTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Kind switch
        {
            TargetKind.Date => "Date",
            TargetKind.Correspondent => "Correspondent",
            TargetKind.DocumentType => "Document type",
            TargetKind.Tag => "Tag " + target.Name,
            _ => target.Name,
        };
    }

    public static string For(DraftProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return problem.Kind switch
        {
            DraftProblemKind.TitleMissing => "The title is empty.",
            DraftProblemKind.TitleTooLong => "The title is longer than 128 characters.",
            DraftProblemKind.DateInvalid => "The date is not a valid date (YYYY-MM-DD).",
            DraftProblemKind.NameTooLong => $"A name ({problem.Name}) is longer than 128 characters.",
            DraftProblemKind.FieldInvalid => $"{problem.Name}: {(problem.FieldProblem is { } fieldProblem ? For(fieldProblem) : "invalid value")}",
            _ => problem.Kind.ToString(),
        };
    }

    public static string For(FieldValueProblem problem) => problem switch
    {
        FieldValueProblem.AmountOrCurrencyUnclear => "amount or currency unclear (for example 123,45 EUR)",
        FieldValueProblem.DateFormat => "not a date (YYYY-MM-DD)",
        FieldValueProblem.TooLong => "longer than 128 characters",
        FieldValueProblem.UnsupportedType => "Kenny cannot write this field type",
        _ => problem.ToString(),
    };

    public static string For(DocumentEditProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return problem.Problem switch
        {
            DocumentCorrectionProblem.TitleMissing => "The title is empty.",
            DocumentCorrectionProblem.TitleTooLong => "The title is longer than 128 characters.",
            DocumentCorrectionProblem.DateInvalid => "The date is not a valid date (YYYY-MM-DD).",
            DocumentCorrectionProblem.LabelTooLong => "A correspondent, type or tag name is longer than 128 characters.",
            DocumentCorrectionProblem.FieldInvalid => problem.Detail is null
                ? "The value does not fit this field's type."
                : $"The value is invalid: {problem.Detail}.",
            _ => problem.Problem.ToString(),
        };
    }

    public static string For(SettingsProblem problem) => problem switch
    {
        SettingsProblem.DateFormat => "The date format must show day, month and year, such as dd.MM.yyyy.",
        SettingsProblem.TimeFormat => "The time format is not a valid .NET format, such as HH:mm.",
        SettingsProblem.DailyLimit => "The daily Mistral limit must be between $0 and $1,000.",
        SettingsProblem.RetentionDays => "Empty job retention must be between 1 and 365 days.",
        SettingsProblem.SessionDays => "The session length must be between 1 and 365 days.",
        SettingsProblem.InvalidConfiguration => "These settings would make Kenny's configuration invalid. The log names the setting.",
        SettingsProblem.ArchiveContextInvalid => "The archive context is not valid OmNom JSON. The log names the kind of validation error, never a value.",
        SettingsProblem.ArchiveExportNotWritable => "The database change was not saved because context.json cannot be replaced. Check the mount, directory permissions and ownership; it must be writable, not a read-only single-file mount.",
        SettingsProblem.ArchiveVocabularyInUse => "The database change was not saved because a removed tag or field, or a changed field type, is still used by an archive document.",
        _ => problem.ToString(),
    };
}
