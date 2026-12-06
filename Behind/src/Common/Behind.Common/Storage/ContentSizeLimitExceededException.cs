namespace Behind.Common.Storage;

public sealed class ContentSizeLimitExceededException() : IOException("Content exceeds the permitted size.");
