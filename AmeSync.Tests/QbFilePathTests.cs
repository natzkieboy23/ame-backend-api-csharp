using AmeSync.Qb;

namespace AmeSync.Tests;

public class QbFilePathTests
{
    // Z: is mapped to \\SERVER\QB on the client PC; C: is a local disk.
    private static string? Drives(string drive) => drive.ToUpperInvariant() == "Z:" ? @"\\SERVER\QB" : null;

    [Fact]
    public void Mapped_drive_and_network_path_of_the_same_file_are_the_same_file()
    {
        Assert.True(QbFilePath.SameFile(@"Z:\Alona Marietta Enterprises - Caltex.QBW",
                                        @"\\SERVER\QB\Alona Marietta Enterprises - Caltex.qbw", Drives));
    }

    [Fact]
    public void Same_path_in_other_case_or_slashes_is_the_same_file()
    {
        Assert.True(QbFilePath.SameFile(@"z:/Company.QBW", @"Z:\company.qbw", Drives));
    }

    [Fact]
    public void Another_company_file_is_not_the_same_file()
    {
        Assert.False(QbFilePath.SameFile(@"Z:\Alona Marietta Enterprises - Caltex.QBW", @"\\SERVER\QB\Other Company.QBW", Drives));
    }

    [Fact]
    public void Same_file_name_in_another_folder_is_not_the_same_file()
    {
        Assert.False(QbFilePath.SameFile(@"C:\QB\Company.QBW", @"\\SERVER\QB\Company.QBW", Drives));
    }

    [Fact]
    public void Share_returned_with_a_trailing_backslash_still_matches()
    {
        Assert.True(QbFilePath.SameFile(@"Y:\MJL MAMAY\mjl mamay.qbw", @"\\PC\Data\MJL MAMAY\mjl mamay.qbw",
            d => d == "Y:" ? @"\\PC\Data\" : null));
    }

    [Fact]
    public void Empty_path_is_never_the_same_file()
    {
        Assert.False(QbFilePath.SameFile("", @"Z:\Company.QBW", Drives));
    }
}
