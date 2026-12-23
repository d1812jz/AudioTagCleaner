namespace AudioTagCleaner.Models;

public sealed record ScanProgress(string Phase, int Processed, int Total, bool Indeterminate, IReadOnlyList<TrackItem>? Batch);
public sealed record ScanResult(int TotalTracks, int FolderCount);
public sealed record AnalysisProgress(int Processed, int Total);
public sealed record ApplyResult(TrackItem Track, bool Success, string? Error, string? NewFullPath, bool TagsWritten, string Artist, string Title);
public sealed record ApplyProgress(int Processed, int Total, ApplyResult Result);