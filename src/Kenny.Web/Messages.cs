using Kenny.Core.Access;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Core.Paperless;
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
        SignInOutcome.WrongCredentials => "Paperless did not accept this username and password.",
        SignInOutcome.TooManyAttempts => "Too many failed attempts. Try again in 15 minutes.",
        SignInOutcome.NotInGroup => "Your Paperless account is not allowed to use Kenny. Ask the administrator to add you to Kenny's group in Paperless.",
        SignInOutcome.GroupMissing => "Kenny's sign-in group does not exist in Paperless yet. Ask the administrator to create it.",
        SignInOutcome.ServiceNotAllowed => "Kenny cannot check group membership: its Paperless token is missing or may not read users and groups. Ask the administrator.",
        _ => "Paperless is not reachable at the moment. Try again shortly.",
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
        JobCommandResult.InvalidDraft => "Fix the problems listed above before uploading.",
        _ => result.ToString(),
    };

    public static string For(JobState state) => state switch
    {
        JobState.Scanning => "Scanning",
        JobState.Processing => "Processing",
        JobState.Review => "Ready for review",
        JobState.Uploading => "Uploading",
        JobState.Finishing => "Finishing",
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

    public static string For(UploadStep step) => step switch
    {
        UploadStep.Checking => "Checking whether Paperless already has this PDF…",
        UploadStep.Labels => "Creating missing correspondent, document type and tags…",
        UploadStep.Sending => "Sending the PDF to Paperless…",
        UploadStep.WaitingForPaperless => "Paperless is processing the document…",
        UploadStep.Finishing => "Writing owner, custom fields, full text and note…",
        UploadStep.Verifying => "Checking what Paperless stored…",
        _ => step.ToString(),
    };

    public static string For(PaperlessProblem problem) => problem switch
    {
        PaperlessProblem.NoToken => "No Paperless API token: the token file of the user kenny is missing or empty.",
        PaperlessProblem.Unauthorized => "Paperless refused the token of the user kenny. An administrator needs to check it.",
        PaperlessProblem.Forbidden => "The Paperless user kenny lacks a permission. An administrator needs to check its permissions.",
        PaperlessProblem.NotFound => "Paperless does not know the document or address Kenny asked for.",
        PaperlessProblem.Rejected => "Paperless refused the request. The log has the status code.",
        PaperlessProblem.ServerError => "Paperless had an internal error. Try again later.",
        PaperlessProblem.Unreachable => "Paperless did not answer.",
        PaperlessProblem.InvalidResponse => "Paperless gave an answer Kenny cannot read.",
        PaperlessProblem.ConsumptionFailed => "Paperless could not process the PDF. You can try again or discard the job.",
        PaperlessProblem.StillProcessing => "Paperless is still processing the document. Retry asks again; it does not upload twice.",
        PaperlessProblem.MissingCustomField => "A custom field does not exist in Paperless; Kenny never creates one. An administrator needs to add it:",
        PaperlessProblem.InvalidDraft => "Some values cannot be written. Go back to the review and fix:",
        PaperlessProblem.Mismatch => "The document is in Paperless, but these values differ from what Kenny wrote; Retry writes them again:",
        _ => problem.ToString(),
    };

    public static string For(DraftProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return problem.Kind switch
        {
            DraftProblemKind.TitleMissing => "The title is empty.",
            DraftProblemKind.TitleTooLong => "The title is longer than 128 characters.",
            DraftProblemKind.DateInvalid => "The date is not a valid date (YYYY-MM-DD).",
            DraftProblemKind.CorrespondentUnclear => "Several existing correspondents fit this name. Pick one from the list.",
            DraftProblemKind.NameTooLong => $"A name ({problem.Name}) is longer than 128 characters.",
            DraftProblemKind.FieldInvalid => $"{problem.Name}: {(problem.FieldProblem is { } fieldProblem ? For(fieldProblem) : "invalid value")}",
            DraftProblemKind.FieldMissingInPaperless => $"The custom field {problem.Name} does not exist in Paperless; an administrator needs to add it.",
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

    public static string For(PartnerMatchKind kind) => kind switch
    {
        PartnerMatchKind.Existing => "existing",
        PartnerMatchKind.New => "new, will be created",
        PartnerMatchKind.Unclear => "unclear",
        _ => kind.ToString(),
    };

    public static string For(SettingsProblem problem) => problem switch
    {
        SettingsProblem.DateFormat => "The date format must show day, month and year, such as dd.MM.yyyy.",
        SettingsProblem.TimeFormat => "The time format is not a valid .NET format, such as HH:mm.",
        SettingsProblem.DailyLimit => "The daily Mistral limit must be between $0 and $1,000.",
        SettingsProblem.RetentionDays => "Unfinished jobs must be kept between 1 and 365 days.",
        SettingsProblem.SessionDays => "The session length must be between 1 and 365 days.",
        SettingsProblem.SignInGroupEmpty => "The sign-in group is required.",
        SettingsProblem.SignInGroupMissing => "Paperless has no group with this name. Create it in Paperless first.",
        SettingsProblem.NotInSignInGroup => "You are not a member of this group, so you would lock yourself out. Add yourself to it in Paperless first.",
        SettingsProblem.PaperlessUnavailable => "Kenny could not check the sign-in group in Paperless.",
        SettingsProblem.InvalidConfiguration => "These settings would make Kenny's configuration invalid. The log names the setting.",
        _ => problem.ToString(),
    };
}
