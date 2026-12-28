namespace Tokama.Features.Digests.Run;

/// <summary>What every log line of a run carries.</summary>
internal readonly record struct RunIds(long UserId, long ProfileId, long DigestId);
