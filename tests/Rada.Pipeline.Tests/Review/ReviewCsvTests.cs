using Rada.Pipeline.Review;

namespace Rada.Pipeline.Tests.Review;

public sealed class ReviewCsvTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("rada-review-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task Dates_are_written_in_iso_8601_and_text_with_commas_is_quoted()
    {
        var path = await ReviewCsv.WriteAsync(_directory, "sample.csv", ["date", "at", "title"],
            [[new DateOnly(2021, 7, 1), new DateTime(2021, 7, 1, 15, 40, 5), "Про законопроєкт, «5599»"]], CancellationToken.None);

        var lines = await File.ReadAllLinesAsync(path);

        Assert.Equal("date,at,title", lines[0].TrimStart('﻿'));
        Assert.Equal("2021-07-01,2021-07-01T15:40:05,\"Про законопроєкт, «5599»\"", lines[1]);
    }
}
