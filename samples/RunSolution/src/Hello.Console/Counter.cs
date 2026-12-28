internal static class Counter
{
    public static async Task<int> SumAsync(int count)
    {
        var total = 0;
        for (var value = 1; value <= count; value++)
        {
            await Task.Delay(1);
            total += value;
        }

        return total;
    }
}
