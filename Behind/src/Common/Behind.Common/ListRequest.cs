namespace Behind.Common;

public sealed record ListRequest(Flipper Flipper, Option<string> Search, Option<string> Letter);
