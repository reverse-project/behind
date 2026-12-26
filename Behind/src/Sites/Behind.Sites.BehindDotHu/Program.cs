using Behind.Sites.BehindDotHu;

await WebApplication
    .CreateSlimBuilder(args)
    .AddBehindDotHu()
    .Build()
    .UseBehindDotHu()
    .RunAsync();
