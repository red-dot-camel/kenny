namespace Kenny.Core.Imaging;

/// <summary>What the enhancement did to one page. Kept in the job folder, so the review can show and undo it.</summary>
public sealed record EnhancedPage(int Number, double SkewAngle, bool Deskewed, double DarkShare, bool Blank);
