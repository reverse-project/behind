using Behind.Operator.Database.Migrator;

try
{
    await OperatorMigrator.RunAsync(args);
    return 0;
}
catch (InvalidDataException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
catch (FileNotFoundException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
