namespace Kenny.Core.Jobs;

/// <summary>Where an upload is (docs/design.md, "Upload to Paperless", steps 1 to 5), for the job page.</summary>
public enum UploadStep
{
    /// <summary>Step 1: is the PDF already in Paperless?</summary>
    Checking,

    /// <summary>Step 2: missing correspondent, type and tags are created.</summary>
    Labels,

    /// <summary>Step 3: the PDF goes to <c>post_document</c>.</summary>
    Sending,

    /// <summary>Step 3: Paperless consumes the file.</summary>
    WaitingForPaperless,

    /// <summary>Step 4: owner, custom fields, marker, full text and note.</summary>
    Finishing,

    /// <summary>Step 5: Paperless is read again and compared.</summary>
    Verifying,
}
