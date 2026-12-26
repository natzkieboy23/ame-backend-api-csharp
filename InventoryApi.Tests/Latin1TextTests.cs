using InventoryApi.Helpers;

namespace InventoryApi.Tests;

public class Latin1TextTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Restock display #12")]
    [InlineData("Niño – 5€")] // ñ, en dash and euro sign are all in Windows-1252
    public void Accepts_text_that_latin1_can_store(string? text) =>
        Assert.True(Latin1Text.CanStore(text));

    [Theory]
    [InlineData("₱500")]
    [InlineData("done 👍")]
    [InlineData("库存")]
    public void Rejects_text_that_latin1_cannot_store(string text) =>
        Assert.False(Latin1Text.CanStore(text));
}
