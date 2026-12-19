using System.Text.Json;
using Bunker;
using Xunit;

public class MassGiveTests
{
    private static List<KitItem> Kit(params (string Item, int Amount)[] lines) => lines.Select(l => new KitItem { Item = l.Item, Amount = l.Amount }).ToList();

    [Fact]
    public void Items_are_added_and_the_same_item_again_tops_up_the_amount()
    {
        var list = new List<KitItem>();
        Assert.Null(MassGive.Add(list, "wood", 1000));
        Assert.Null(MassGive.Add(list, " stones ", 500));
        Assert.Null(MassGive.Add(list, "WOOD", 250));
        Assert.Equal(2, list.Count);
        Assert.Equal(1250, list[0].Amount);
        Assert.Equal("stones", list[1].Item);
    }

    [Fact]
    public void Topping_up_never_goes_past_the_largest_amount()
    {
        var list = new List<KitItem>();
        MassGive.Add(list, "wood", 90_000);
        MassGive.Add(list, "wood", 90_000);
        Assert.Equal(MassGive.MaxAmount, list[0].Amount);
    }

    [Theory]
    [InlineData("wood; quit", 10)]
    [InlineData("wood\" \"x", 10)]
    [InlineData("", 10)]
    [InlineData("wood", 0)]
    [InlineData("wood", 100_001)]
    public void Unsafe_items_and_impossible_amounts_are_refused(string item, int amount)
    {
        var list = new List<KitItem>();
        Assert.NotNull(MassGive.Add(list, item, amount));
        Assert.Empty(list);
    }

    [Fact]
    public void A_list_has_a_limit_but_topping_up_still_works_when_it_is_full()
    {
        var list = new List<KitItem>();
        for (var i = 0; i < MassGive.MaxItems; i++) Assert.Null(MassGive.Add(list, "item" + i, 1));
        Assert.NotNull(MassGive.Add(list, "one.too.many", 1));
        Assert.Null(MassGive.Add(list, "item0", 5));
        Assert.Equal(MassGive.MaxItems, list.Count);
    }

    [Fact]
    public void Everyone_gets_one_giveall_per_item()
    {
        var commands = MassGive.Commands(Kit(("wood", 10000), ("rifle.ak", 1)), everyone: true, new[] { "76561198000000001" });
        Assert.Equal(new[] { "inventory.giveall \"wood\" 10000", "inventory.giveall \"rifle.ak\" 1" }, commands);
    }

    [Fact]
    public void A_chosen_group_gets_the_whole_list_player_by_player()
    {
        var commands = MassGive.Commands(Kit(("wood", 100), ("stones", 50)), everyone: false, new[] { "76561198000000001", "76561198000000002" });
        Assert.Equal(new[]
        {
            "inventory.giveto \"76561198000000001\" \"wood\" 100",
            "inventory.giveto \"76561198000000001\" \"stones\" 50",
            "inventory.giveto \"76561198000000002\" \"wood\" 100",
            "inventory.giveto \"76561198000000002\" \"stones\" 50",
        }, commands);
    }

    [Fact]
    public void Odd_player_ids_and_repeats_are_left_out()
    {
        var commands = MassGive.Commands(Kit(("wood", 1)), everyone: false, new[] { "76561198000000001", "76561198000000001", "\"; quit", "" });
        Assert.Single(commands);
    }

    [Fact]
    public void A_bad_line_that_slipped_into_a_saved_kit_is_skipped()
    {
        var kit = Kit(("wood", 10), ("evil;quit", 10), ("stones", 0));
        Assert.Equal(new[] { "inventory.giveall \"wood\" 10" }, MassGive.Commands(kit, everyone: true, Array.Empty<string>()));
    }

    [Theory]
    [InlineData(0, "nothing")]
    [InlineData(1, "wood x10,000")]
    [InlineData(2, "wood x10,000 and stones x5,000")]
    [InlineData(3, "wood x10,000, stones x5,000 and metal.fragments x2,500")]
    [InlineData(5, "wood x10,000, stones x5,000, metal.fragments x2,500 and 2 more")]
    public void The_list_is_described_in_plain_words(int count, string expected)
    {
        var all = Kit(("wood", 10000), ("stones", 5000), ("metal.fragments", 2500), ("cloth", 100), ("rifle.ak", 1));
        Assert.Equal(expected, MassGive.Describe(all.Take(count).ToList()));
    }

    [Fact]
    public void The_time_it_takes_is_the_gaps_between_commands()
    {
        Assert.Equal(TimeSpan.Zero, MassGive.Duration(1));
        Assert.Equal(TimeSpan.FromMilliseconds(99 * MassGive.Gap.TotalMilliseconds), MassGive.Duration(100));
    }

    [Fact]
    public void A_kit_is_saved_as_a_copy_and_a_kit_with_the_same_name_is_replaced()
    {
        var kits = new List<GiveKit>();
        var list = Kit(("wood", 100));
        Assert.Null(MassGive.SaveKit(kits, "Starter", list));
        list[0].Amount = 999; // changing the list afterwards must not change the saved kit
        Assert.Equal(100, kits[0].Items[0].Amount);

        Assert.Null(MassGive.SaveKit(kits, "starter", Kit(("stones", 5))));
        var kit = Assert.Single(kits);
        Assert.Equal("starter", kit.Name);
        Assert.Equal("stones", Assert.Single(kit.Items).Item);
    }

    [Theory]
    [InlineData("", "Give the kit a name.")]
    [InlineData("   ", "Give the kit a name.")]
    public void A_kit_needs_a_name(string name, string expected) =>
        Assert.Equal(expected, MassGive.SaveKit(new List<GiveKit>(), name, Kit(("wood", 1))));

    [Fact]
    public void A_kit_needs_items_and_a_sensible_name_length()
    {
        Assert.NotNull(MassGive.SaveKit(new List<GiveKit>(), "Empty", new List<KitItem>()));
        Assert.NotNull(MassGive.SaveKit(new List<GiveKit>(), new string('k', MassGive.MaxKitName + 1), Kit(("wood", 1))));
    }

    [Fact]
    public void Saved_kits_survive_the_settings_file()
    {
        var s = new AppSettings();
        MassGive.SaveKit(s.GiveKits, "Raid kit", Kit(("explosive.timed", 4), ("ammo.rocket.basic", 6)));
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
        var kit = Assert.Single(back.GiveKits);
        Assert.Equal("Raid kit", kit.Name);
        Assert.Equal(6, kit.Items[1].Amount);
    }
}
