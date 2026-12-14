namespace Behind.Common;

public static class ContentAgePolicy
{
    public const int MaximumAge = 150;

    public static int Age(Option<DateOnly> birthday, DateOnly today) =>
        birthday.Match(
            () => -1,
            date =>
            {
                if (date > today)
                {
                    return -1;
                }

                var years = today.Year - date.Year;
                return date.AddYears(years) > today ? years - 1 : years;
            });

    public static bool Allows(int minimumAge, Option<DateOnly> birthday, DateOnly today) =>
        minimumAge == 0 || Age(birthday, today) >= minimumAge;
}
