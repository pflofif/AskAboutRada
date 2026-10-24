using Rada.Core.Linking;

namespace Rada.Core.Tests.Linking;

public class PersonLinkerTests
{
    private static readonly DateOnly Birth1983 = new(1983, 3, 24);

    [Fact]
    public void Photo_id_is_taken_from_the_ix_convocation_photo_url()
    {
        Assert.Equal("d223_1", PersonLinker.PhotoIdFromUrl("http://static.rada.gov.ua/dep_img9/d223_1.jpg"));
        Assert.Null(PersonLinker.PhotoIdFromUrl("http://static.rada.gov.ua/dep_img8/d223_1.jpg"));
    }

    [Fact]
    public void Both_keys_agreeing_give_the_strongest_link()
    {
        var (links, conflicts) = PersonLinker.Link(
            [new("МаксимІгоровичПашковський.1983", ["Пашковський Максим Ігорович"], Birth1983, ["d11_1"])],
            [new(2, 21253, "Пашковський Максим Ігорович", Birth1983, "d11_1")]);

        Assert.Equal([new PersonLink("МаксимІгоровичПашковський.1983", 2, "photo+name_birth")], links);
        Assert.Empty(conflicts);
    }

    [Fact]
    public void Deputy_who_changed_surname_links_to_both_roll_call_ids()
    {
        var birth = new DateOnly(1977, 1, 1);
        var (links, _) = PersonLinker.Link(
            [new("ТетянаВасилівнаСкрипка.1977", ["Скрипка Тетяна Василівна"], birth, [])],
            [new(134, 21214, "Рябуха Тетяна Василівна", birth, "d157_1"), new(450, 21214, "Скрипка Тетяна Василівна", birth, "d157_1")]);

        Assert.Equal([134, 450], links.Select(l => l.RadaId).Order());
        Assert.All(links, l => Assert.Equal("name_birth", l.Method));
    }

    [Fact]
    public void Keys_pointing_at_different_deputies_give_no_link()
    {
        var (links, conflicts) = PersonLinker.Link(
            [new("Особа.1983", ["Пашковський Максим Ігорович"], Birth1983, ["d99_1"])],
            [new(2, 1, "Пашковський Максим Ігорович", Birth1983, "d11_1"), new(3, 2, "Інший Депутат Іванович", null, "d99_1")]);

        Assert.Empty(links);
        Assert.Contains("photo says", Assert.Single(conflicts).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Deputy_claimed_by_two_persons_is_not_linked()
    {
        var (links, conflicts) = PersonLinker.Link(
            [new("А.1983", [], null, ["d11_1"]), new("Б.1983", [], null, ["d11_1"])],
            [new(2, 1, "Пашковський Максим Ігорович", Birth1983, "d11_1")]);

        Assert.Empty(links);
        Assert.Equal(2, conflicts.Count);
    }

    [Fact]
    public void Same_name_without_matching_birth_date_does_not_link()
    {
        var (links, conflicts) = PersonLinker.Link(
            [new("Особа.1990", ["Пашковський Максим Ігорович"], new DateOnly(1990, 1, 1), [])],
            [new(2, 1, "Пашковський Максим Ігорович", Birth1983, null)]);

        Assert.Empty(links);
        Assert.Empty(conflicts);
    }
}
