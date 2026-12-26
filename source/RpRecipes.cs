using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using SlappyProps;

namespace GrabbySlappy;

// Drinks to make: what goes in, into which glass, and what's on top. How each one looks and how strong it is isn't written down
// anywhere - it's worked out from what's in it (RpMix.cs, RpStrength.cs), so a drink of your own is as good as one of these.
// A line's all it takes to add one.
internal static class RpRecipes {
    internal enum Shelf { Cocktails, Shots, WineAndBeer, Coffee, Tea, Chocolate, Milkshakes, Sodas, Fresh, House }
    internal static string Name(Shelf s) => s switch { Shelf.WineAndBeer => "Wine and beer", Shelf.Chocolate => "Hot chocolate", Shelf.Fresh => "No alcohol", Shelf.House => "House specials", _ => s.ToString() };

    /// <summary>Something to pour in: how a full glass of it looks (sRGB), how cloudy, how fizzy, how much alcohol, and whether it sinks (over 0) or floats.</summary>
    internal readonly record struct Thing(string Name, Vector3 Colour, float Cloud = 0, float Fizz = 0, float Strength = 0, float Heavy = 0) {
        internal RpMix.Drink Drink => new(Colour, Cloud, Fizz, Strength, Heavy);     // (its strength goes where RpMix keeps "drinks": shared out by the ml)
    }
    private static Vector3 C(string hex) { var b = Convert.FromHexString(hex); return new Vector3(b[0], b[1], b[2]) / 255f; }
    internal static readonly Dictionary<string, Thing> Things = new() {
        // spirits
        ["vodka"] = new("Vodka", C("DCE6EA"), 0, 0, .40f), ["gin"] = new("Gin", C("DEE8EA"), 0, 0, .40f), ["rum"] = new("White rum", C("E2E8E2"), 0, 0, .38f), ["darkrum"] = new("Dark rum", C("7A3A12"), 0, 0, .40f),
        ["tequila"] = new("Tequila", C("EAE2C0"), 0, 0, .38f), ["whiskey"] = new("Whiskey", C("B5661A"), 0, 0, .43f), ["brandy"] = new("Brandy", C("A34E12"), 0, 0, .40f), ["absinthe"] = new("Absinthe", C("9CD67C"), .06f, 0, .60f),
        // liqueurs
        ["orangeliqueur"] = new("Orange liqueur", C("F0CE84"), 0, 0, .40f, .2f), ["blueliqueur"] = new("Blue orange liqueur", C("0070D8"), 0, 0, .25f, .3f), ["coffeeliqueur"] = new("Coffee liqueur", C("2A130A"), 0, 0, .20f, .7f),
        ["irishcream"] = new("Irish cream", C("CFAE88"), .75f, 0, .17f, .1f), ["melonliqueur"] = new("Melon liqueur", C("35C044"), 0, 0, .20f, .4f), ["peachliqueur"] = new("Peach liqueur", C("F6CE98"), 0, 0, .20f, .3f),
        ["elderflower"] = new("Elderflower liqueur", C("EDE6B0"), 0, 0, .20f, .3f), ["bitterorange"] = new("Bitter red aperitif", C("D8261A"), 0, 0, .24f, .2f), ["herbal"] = new("Herbal liqueur", C("3A1A0A"), 0, 0, .35f, .3f),
        ["amaretto"] = new("Almond liqueur", C("A85418"), 0, 0, .28f, .3f), ["mintliqueur"] = new("Mint liqueur", C("0A8A54"), 0, 0, .24f, .5f), ["redvermouth"] = new("Red vermouth", C("7E2214"), 0, 0, .16f, .1f), ["dryvermouth"] = new("Dry vermouth", C("ECE6BC"), 0, 0, .18f),
        // wine, beer
        ["redwine"] = new("Red wine", C("5A0A1C"), 0, 0, .135f), ["whitewine"] = new("White wine", C("EFE3A2"), 0, 0, .12f), ["rose"] = new("Rosé", C("F2A79A"), 0, 0, .12f), ["champagne"] = new("Champagne", C("EFDC9A"), 0, .9f, .12f), ["sake"] = new("Sake", C("ECE8D0"), .02f, 0, .15f), ["beer"] = new("Beer", C("E3A32A"), .03f, .6f, .05f), ["stout"] = new("Stout", C("1C0C06"), .02f, .3f, .05f), ["cider"] = new("Cider", C("E6B450"), 0, .6f, .05f),
        // coffee, tea, cocoa
        ["espresso"] = new("Espresso", C("2B1208"), .10f, 0, 0, -.2f), ["coffee"] = new("Coffee", C("3A1A0A"), .03f), ["coldbrew"] = new("Cold brew", C("30150A"), 0),
        ["blacktea"] = new("Black tea", C("B24A12"), 0), ["greentea"] = new("Green tea", C("CBC668"), .03f), ["herbtea"] = new("Herbal tea", C("E2B64A"), 0), ["fruittea"] = new("Fruit tea", C("C01C38"), 0), ["mintea"] = new("Mint tea", C("C7C56E"), 0),
        ["matcha"] = new("Matcha", C("6E9A34"), .55f, 0, 0, -.2f), ["chai"] = new("Chai", C("A2521E"), .10f), ["taro"] = new("Taro", C("A98BC6"), .85f), ["cocoa"] = new("Cocoa", C("5A2A14"), .55f), ["whitecocoa"] = new("White chocolate", C("F2E2BC"), .95f),
        // milk and what's sweet
        ["milk"] = new("Milk", C("F7F3EA"), 1, 0, 0, .15f), ["foam"] = new("Milk foam", C("FBF7EF"), 1, 0, 0, -1), ["creamy"] = new("Cream", C("FBF1DC"), 1, 0, 0, -.8f), ["oatmilk"] = new("Oat milk", C("E9DCC2"), .95f, 0, 0, .15f), ["coconut"] = new("Coconut cream", C("F8F5EE"), 1),
        ["icecream"] = new("Vanilla ice cream", C("F6E7BE"), 1), ["chocsyrup"] = new("Chocolate syrup", C("2E1208"), .35f, 0, 0, 1), ["caramel"] = new("Caramel", C("B5651A"), .25f, 0, 0, 1), ["vanilla"] = new("Vanilla syrup", C("E9CC8E"), 0, 0, 0, .9f), ["cookie"] = new("Cookie crumbs", C("463630"), .8f), ["honey"] = new("Honey", C("E0980E"), 0, 0, 0, 1), ["mintsyrup"] = new("Mint syrup", C("0A8A54"), 0, 0, 0, .9f), ["melonsyrup"] = new("Melon syrup", C("1CB01C"), 0, 0, 0, .9f), ["sugar"] = new("Sugar syrup", C("F2EEDC"), 0, 0, 0, .9f),
        // fruit
        ["lime"] = new("Lime", C("D3E49A"), .25f), ["lemon"] = new("Lemon", C("F0EBA0"), .28f), ["orange"] = new("Orange juice", C("F79A16"), .55f), ["cranberry"] = new("Cranberry", C("C2142C"), .03f), ["pineapple"] = new("Pineapple", C("F6D64A"), .45f), ["tomato"] = new("Tomato", C("C4261A"), .92f), ["apple"] = new("Apple juice", C("E6B24A"), .02f), ["peach"] = new("Peach", C("F6AE5E"), .5f), ["passion"] = new("Passion fruit", C("F2A416"), .45f), ["mango"] = new("Mango", C("F59A1C"), .8f), ["grapefruit"] = new("Grapefruit", C("F28A72"), .4f), ["watermelon"] = new("Watermelon", C("EE4A52"), .35f),
        ["strawberry"] = new("Strawberry", C("DE2440"), .6f, 0, 0, .5f), ["banana"] = new("Banana", C("F3DC8C"), .95f), ["blueberry"] = new("Blueberry", C("3D2A78"), .5f), ["raspberry"] = new("Raspberry", C("C8143C"), .4f), ["cherry"] = new("Cherry", C("9C0A24"), .2f), ["grenadine"] = new("Grenadine", C("B80A1C"), 0, 0, 0, 1), ["bluerasp"] = new("Blue raspberry syrup", C("0062E0"), 0, 0, 0, .9f), ["cucumber"] = new("Cucumber", C("B6D890"), .15f),
        // fizz and water
        ["soda"] = new("Soda water", C("E9F1F3"), 0, 1), ["tonic"] = new("Tonic", C("E6EFF2"), 0, .9f), ["cola"] = new("Cola", C("2C0E06"), 0, .9f), ["lemonade"] = new("Lemonade", C("F3EDB4"), .15f, .5f), ["gingerale"] = new("Ginger ale", C("EAC97E"), 0, .9f), ["orangesoda"] = new("Orange soda", C("FF8410"), .06f, .9f), ["creamsoda"] = new("Cream soda", C("E7A948"), 0, .8f), ["energy"] = new("Energy drink", C("DCE038"), 0, .9f), ["water"] = new("Water", C("E4EEF2")), ["hotwater"] = new("Hot water", C("E4EEF2")),
    };

    /// <summary>Pour: 0 let down slowly, so it stays in layers; 1 all stirred together. Froth: millimetres on top, in Foam's colour. Ice shows when Tops has it.</summary>
    internal sealed record Recipe(string Id, string Name, Shelf Shelf, string Glass, string Parts, Top Tops = Top.None, float Pour = 1, float Froth = 0, string Foam = "EFDDBE", Art Art = Art.None, string Slice = "", string Drizzle = "", string Straw = "", bool Hot = false, float Full = 1) {
        internal IEnumerable<(string Thing, float Ml)> In() => Read(Parts);
    }
    /// <summary>"vodka 45, cola 150": what's in it, in ml.</summary>
    internal static IEnumerable<(string Thing, float Ml)> Read(string parts) {
        foreach(var one in parts.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) {
            var at = one.LastIndexOf(' ');
            if(at > 0 && Things.ContainsKey(one[..at]) && float.TryParse(one[(at + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var ml) && ml > 0) yield return (one[..at], ml);
        }
    }

    private const Top IceStraw = Top.Ice | Top.Straw;
    internal static readonly Recipe[] All = {
        // ---- cocktails
        new("oldfashioned", "Old Fashioned", Shelf.Cocktails, "rp_rocks", "whiskey 60, sugar 6", Top.Ice | Top.Garnish, Slice: "F08A1C", Full: .62f),
        new("negroni", "Negroni", Shelf.Cocktails, "rp_rocks", "gin 30, bitterorange 30, redvermouth 30", Top.Ice | Top.Garnish, Slice: "F08A1C", Full: .66f),
        new("whiskeysour", "Whiskey Sour", Shelf.Cocktails, "rp_rocks", "whiskey 45, lemon 25, sugar 15", Top.Ice | Top.Garnish, Froth: 6, Foam: "F6EBCB", Full: .80f),
        new("whiterussian", "White Russian", Shelf.Cocktails, "rp_rocks", "coffeeliqueur 30, vodka 45, creamy 35", Top.Ice, Pour: .06f, Full: .80f),
        new("margarita", "Margarita", Shelf.Cocktails, "rp_martini", "tequila 45, orangeliqueur 25, lime 30", Top.Salt, Full: .90f),
        new("martini", "Martini", Shelf.Cocktails, "rp_martini", "gin 60, dryvermouth 10", Top.Garnish, Full: .82f),
        new("cosmo", "Cosmopolitan", Shelf.Cocktails, "rp_martini", "vodka 40, orangeliqueur 15, cranberry 40, lime 10", Full: .88f),
        new("espressomartini", "Espresso Martini", Shelf.Cocktails, "rp_martini", "vodka 45, coffeeliqueur 25, espresso 35", Froth: 7, Foam: "C89A66", Full: .90f),
        new("daiquiri", "Strawberry Daiquiri", Shelf.Cocktails, "rp_coupe", "rum 45, strawberry 50, lime 20, sugar 10", Top.Garnish, Full: .95f),
        new("manhattan", "Manhattan", Shelf.Cocktails, "rp_coupe", "whiskey 50, redvermouth 20", Top.Garnish, Full: .80f),
        new("sidecar", "Sidecar", Shelf.Cocktails, "rp_coupe", "brandy 45, orangeliqueur 20, lemon 20", Top.Salt, Full: .85f),
        new("mojito", "Mojito", Shelf.Cocktails, "rp_soda", "rum 50, lime 25, sugar 15, soda 200", IceStraw | Top.Mint | Top.Slices, Slice: "9CCB3B", Straw: "2F7A3A"),
        new("sunrise", "Tequila Sunrise", Shelf.Cocktails, "rp_highball", "grenadine 22, orange 130, tequila 45", IceStraw | Top.Garnish, Pour: .10f, Slice: "F08A1C", Straw: "E8641E"),
        new("bluelagoon", "Blue Lagoon", Shelf.Cocktails, "rp_highball", "vodka 40, blueliqueur 75, lemonade 30, soda 80", IceStraw | Top.Garnish | Top.Umbrella, Straw: "1C6AC8"),
        new("longisland", "Long Island Iced Tea", Shelf.Cocktails, "rp_highball", "vodka 15, gin 15, rum 15, tequila 15, orangeliqueur 15, lemon 25, cola 60", IceStraw | Top.Garnish, Straw: "202226"),
        new("gintonic", "Gin and Tonic", Shelf.Cocktails, "rp_highball", "gin 50, tonic 180", IceStraw | Top.Garnish, Slice: "9CCB3B", Straw: "202226"),
        new("cubalibre", "Rum and Cola", Shelf.Cocktails, "rp_highball", "darkrum 50, cola 170, lime 8", IceStraw | Top.Garnish, Slice: "9CCB3B", Straw: "202226"),
        new("bloodymary", "Bloody Mary", Shelf.Cocktails, "rp_highball", "vodka 45, tomato 150, lemon 12", IceStraw | Top.Salt | Top.Garnish, Straw: "202226"),
        new("moscowmule", "Vodka Mule", Shelf.Cocktails, "rp_soda", "vodka 50, gingerale 200, lime 20", IceStraw | Top.Mint, Slice: "9CCB3B", Straw: "202226"),
        new("pinacolada", "Piña Colada", Shelf.Cocktails, "rp_shake", "rum 50, coconut 70, pineapple 150", Top.Straw | Top.Umbrella | Top.Cherry | Top.Garnish, Slice: "F6D040", Straw: "F2B81C"),
        new("maitai", "Mai Tai", Shelf.Cocktails, "rp_soda", "darkrum 30, orange 60, pineapple 60, orangeliqueur 20, rum 30, lime 20", IceStraw | Top.Umbrella | Top.Mint, Slice: "F08A1C", Straw: "E8641E"),
        new("midorisour", "Melon Sour", Shelf.Cocktails, "rp_highball", "melonliqueur 60, lemon 20, soda 90", IceStraw | Top.Garnish, Straw: "2F7A3A"),
        new("spritz", "Orange Spritz", Shelf.Cocktails, "rp_wine", "bitterorange 45, champagne 90, orange 12, soda 25", Top.Ice | Top.Straw | Top.Garnish, Slice: "F08A1C", Straw: "202226", Full: .95f),
        new("irishcoffee", "Irish Coffee", Shelf.Cocktails, "rp_latte", "coffee 160, whiskey 40, sugar 10", Top.Cream, Hot: true),
        // ---- shots
        new("vodkashot", "Vodka", Shelf.Shots, "rp_shot", "vodka 23"), new("tequilashot", "Tequila", Shelf.Shots, "rp_shot", "tequila 23", Top.Salt), new("whiskeyshot", "Whiskey", Shelf.Shots, "rp_shot", "whiskey 23"),
        new("herbalshot", "Herbal", Shelf.Shots, "rp_shot", "herbal 23"), new("layered", "Three Layers", Shelf.Shots, "rp_shot", "coffeeliqueur 8, irishcream 8, orangeliqueur 7", Pour: 0), new("mintshot", "After Dinner Mint", Shelf.Shots, "rp_shot", "mintliqueur 10, irishcream 12", Pour: 0), new("greenfairy", "Absinthe", Shelf.Shots, "rp_shot", "absinthe 23"),
        // ---- wine and beer
        new("red", "Red wine", Shelf.WineAndBeer, "rp_wine", "redwine 150", Full: .80f), new("white", "White wine", Shelf.WineAndBeer, "rp_wine", "whitewine 150", Full: .80f), new("roseglass", "Rosé", Shelf.WineAndBeer, "rp_wine", "rose 150", Full: .80f), new("bubbly", "Champagne", Shelf.WineAndBeer, "rp_coupe", "champagne 140"), new("sakecup", "Sake", Shelf.WineAndBeer, "rp_shot", "sake 23"),
        new("mulled", "Mulled wine", Shelf.WineAndBeer, "rp_mug", "redwine 220, orange 30, honey 12", Top.Stick, Hot: true), new("lager", "Beer", Shelf.WineAndBeer, "rp_soda", "beer 330", Froth: 17, Foam: "FBF4E2"), new("stoutglass", "Stout", Shelf.WineAndBeer, "rp_soda", "stout 330", Froth: 15, Foam: "E2C79C"), new("ciderglass", "Cider", Shelf.WineAndBeer, "rp_soda", "cider 330", Top.Ice),
        // ---- coffee
        new("espresso", "Espresso", Shelf.Coffee, "rp_espresso", "espresso 45", Froth: 2, Foam: "A5662C", Hot: true), new("macchiato", "Macchiato", Shelf.Coffee, "rp_espresso", "espresso 40, milk 6", Froth: 2, Foam: "B57A40", Art: Art.Heart, Hot: true),
        new("black", "Black coffee", Shelf.Coffee, "rp_mug", "coffee 280", Hot: true), new("whitecoffee", "Coffee with milk", Shelf.Coffee, "rp_mug", "coffee 230, milk 45", Hot: true), new("americano", "Americano", Shelf.Coffee, "rp_mug", "espresso 60, hotwater 200", Froth: 1, Foam: "8A5228", Hot: true),
        new("cappuccino", "Cappuccino", Shelf.Coffee, "rp_cup", "espresso 45, milk 90, foam 50", Froth: 5, Foam: "B4783E", Art: Art.Heart, Hot: true), new("latte", "Latte", Shelf.Coffee, "rp_cup", "espresso 40, milk 150", Froth: 3, Foam: "B98148", Art: Art.Leaf, Hot: true), new("flatwhite", "Flat white", Shelf.Coffee, "rp_cup", "espresso 60, milk 110", Froth: 2, Foam: "A86C34", Art: Art.Tulip, Hot: true),
        new("lattemacchiato", "Latte macchiato", Shelf.Coffee, "rp_latte", "milk 150, espresso 60", Pour: .04f, Froth: 13, Foam: "FAF4E8", Hot: true), new("mocha", "Mocha", Shelf.Coffee, "rp_latte", "chocsyrup 25, espresso 45, milk 180", Top.Cream, Pour: .5f, Drizzle: "3A170A", Hot: true), new("caramellatte", "Caramel latte", Shelf.Coffee, "rp_latte", "caramel 25, milk 170, espresso 45", Top.Cream, Pour: .12f, Drizzle: "A9560F", Hot: true), new("vienna", "Vienna coffee", Shelf.Coffee, "rp_cup", "espresso 60, hotwater 100", Top.Cream, Hot: true),
        new("togo", "Coffee to go", Shelf.Coffee, "rp_togo", "espresso 60, milk 280", Hot: true),
        new("icedcoffee", "Iced coffee", Shelf.Coffee, "rp_soda", "coldbrew 260, milk 40", IceStraw, Pour: .12f, Straw: "202226"), new("icedlatte", "Iced latte", Shelf.Coffee, "rp_latte", "milk 170, espresso 60", IceStraw, Pour: .06f, Straw: "3B2418"), new("coldbrew", "Cold brew", Shelf.Coffee, "rp_highball", "coldbrew 250", IceStraw, Straw: "202226"),
        new("frappe", "Caramel frappé", Shelf.Coffee, "rp_iced", "espresso 60, milk 200, icecream 90, caramel 30", Top.Straw | Top.Cream | Top.Lid, Drizzle: "A9560F", Straw: "2F7A3A"), new("mochafrappe", "Mocha frappé", Shelf.Coffee, "rp_iced", "espresso 50, milk 180, icecream 90, chocsyrup 40", Top.Straw | Top.Cream | Top.Lid, Drizzle: "3A170A", Straw: "2F7A3A"),
        // ---- tea
        new("blacktea", "Black tea", Shelf.Tea, "rp_teacup", "blacktea 180", Hot: true), new("milktea", "Tea with milk", Shelf.Tea, "rp_teacup", "blacktea 160, milk 18", Hot: true), new("greentea", "Green tea", Shelf.Tea, "rp_teacup", "greentea 180", Hot: true), new("herbtea", "Chamomile tea", Shelf.Tea, "rp_teacup", "herbtea 175, honey 5", Hot: true), new("mintea", "Fresh mint tea", Shelf.Tea, "rp_teacup", "mintea 180", Top.Mint, Hot: true), new("fruittea", "Fruit tea", Shelf.Tea, "rp_mug", "fruittea 300", Hot: true),
        new("chailatte", "Chai latte", Shelf.Tea, "rp_mug", "chai 150, milk 130", Top.Stick, Froth: 4, Foam: "D9B084", Hot: true), new("matchalatte", "Matcha latte", Shelf.Tea, "rp_cup", "matcha 60, milk 130", Froth: 3, Foam: "8FB354", Art: Art.Leaf, Hot: true),
        new("lemontea", "Iced lemon tea", Shelf.Tea, "rp_soda", "blacktea 280, lemon 25, sugar 15", IceStraw | Top.Slices | Top.Mint, Straw: "F2C81C"), new("peachtea", "Iced peach tea", Shelf.Tea, "rp_soda", "blacktea 200, peach 90, sugar 15", IceStraw | Top.Mint, Straw: "F08A5C"), new("icedmatcha", "Iced matcha latte", Shelf.Tea, "rp_iced", "milk 260, matcha 110", IceStraw, Pour: .05f, Straw: "2F7A3A"),
        new("boba", "Bubble tea", Shelf.Tea, "rp_iced", "blacktea 240, milk 150, caramel 20", IceStraw | Top.Pearls, Straw: "8A5228"), new("taroboba", "Taro bubble tea", Shelf.Tea, "rp_iced", "taro 200, milk 200", IceStraw | Top.Pearls, Straw: "7A5AA8"), new("strawboba", "Strawberry bubble tea", Shelf.Tea, "rp_iced", "strawberry 70, milk 320", IceStraw | Top.Pearls, Pour: .15f, Straw: "E25A80"),
        // ---- hot chocolate
        new("hotchoc", "Hot chocolate", Shelf.Chocolate, "rp_mug", "cocoa 200, milk 90", Froth: 2, Foam: "8A5530", Hot: true), new("marshmallows", "With marshmallows", Shelf.Chocolate, "rp_mug", "cocoa 210, milk 80", Top.Fluff, Froth: 1, Foam: "7A4626", Hot: true), new("creamchoc", "With whipped cream", Shelf.Chocolate, "rp_mug", "cocoa 210, milk 80", Top.Cream, Drizzle: "3A170A", Hot: true), new("whitechoc", "White hot chocolate", Shelf.Chocolate, "rp_mug", "whitecocoa 280", Top.Fluff, Froth: 2, Foam: "F8EFD8", Hot: true), new("mintchoc", "Mint hot chocolate", Shelf.Chocolate, "rp_mug", "cocoa 230, milk 50, mintsyrup 4", Top.Cream | Top.Mint, Hot: true), new("spikedchoc", "Hot chocolate with rum", Shelf.Chocolate, "rp_mug", "cocoa 210, milk 40, darkrum 40", Top.Cream | Top.Stick, Hot: true),
        // ---- milkshakes
        new("vanillashake", "Vanilla", Shelf.Milkshakes, "rp_shake", "icecream 220, milk 130, vanilla 15", Top.Straw | Top.Cream | Top.Cherry), new("chocshake", "Chocolate", Shelf.Milkshakes, "rp_shake", "icecream 180, milk 110, chocsyrup 60", Top.Straw | Top.Cream | Top.Cherry, Drizzle: "3A170A"), new("strawshake", "Strawberry", Shelf.Milkshakes, "rp_shake", "icecream 180, milk 110, strawberry 80", Top.Straw | Top.Cream | Top.Cherry, Drizzle: "C81E3C"), new("bananashake", "Banana", Shelf.Milkshakes, "rp_shake", "icecream 150, milk 120, banana 110", Top.Straw | Top.Cream, Straw: "F2C81C", Drizzle: "A9560F"),
        new("caramelshake", "Salted caramel", Shelf.Milkshakes, "rp_shake", "icecream 200, milk 110, caramel 55", Top.Straw | Top.Cream, Drizzle: "A9560F", Straw: "8A5228"), new("cookieshake", "Cookies and cream", Shelf.Milkshakes, "rp_shake", "icecream 220, milk 110, cookie 42", Top.Straw | Top.Cream, Drizzle: "2A201C", Straw: "202226"), new("mintshake", "Mint chocolate", Shelf.Milkshakes, "rp_shake", "icecream 210, milk 110, mintsyrup 26", Top.Straw | Top.Cream | Top.Mint, Drizzle: "3A170A", Straw: "2F7A3A"), new("blueshake", "Blueberry", Shelf.Milkshakes, "rp_shake", "icecream 190, milk 110, blueberry 70", Top.Straw | Top.Cream | Top.Cherry, Drizzle: "4A2E8C", Straw: "5A46A8"), new("coffeeshake", "Coffee", Shelf.Milkshakes, "rp_shake", "icecream 200, milk 90, espresso 60", Top.Straw | Top.Cream, Drizzle: "3A170A", Straw: "3B2418"),
        // ---- sodas
        new("lemonade", "Lemonade", Shelf.Sodas, "rp_soda", "lemonade 260, lemon 50", IceStraw | Top.Slices | Top.Mint, Straw: "F2C81C"), new("pinklemonade", "Pink lemonade", Shelf.Sodas, "rp_soda", "lemonade 260, raspberry 14, soda 80", IceStraw | Top.Slices, Straw: "E25A80"), new("cola", "Cola", Shelf.Sodas, "rp_highball", "cola 240", IceStraw | Top.Garnish), new("cherrycola", "Cherry cola", Shelf.Sodas, "rp_shake", "cola 300, cherry 40", IceStraw | Top.Cherry), new("orangesoda", "Orange soda", Shelf.Sodas, "rp_soda", "orangesoda 330", IceStraw | Top.Slices, Slice: "F08A1C", Straw: "E8641E"),
        new("creamsoda", "Cream soda", Shelf.Sodas, "rp_shake", "creamsoda 330", IceStraw, Froth: 8, Foam: "FBF0DA"), new("melonfloat", "Melon cream soda", Shelf.Sodas, "rp_shake", "melonsyrup 90, soda 240", IceStraw | Top.Cream | Top.Cherry, Straw: "2F7A3A"), new("rootfloat", "Cola float", Shelf.Sodas, "rp_shake", "cola 300", Top.Straw | Top.Cream | Top.Cherry, Froth: 12, Foam: "E9CFA6"), new("bluerasp", "Blue raspberry", Shelf.Sodas, "rp_soda", "bluerasp 130, soda 200", IceStraw, Straw: "1C6AC8"), new("ginger", "Ginger ale", Shelf.Sodas, "rp_highball", "gingerale 240", IceStraw | Top.Garnish, Slice: "9CCB3B"), new("energydrink", "Energy drink", Shelf.Sodas, "rp_highball", "energy 240", IceStraw, Straw: "202226"),
        // ---- no alcohol
        new("nojito", "Virgin mojito", Shelf.Fresh, "rp_soda", "lime 35, sugar 20, soda 260", IceStraw | Top.Mint | Top.Slices, Slice: "9CCB3B", Straw: "2F7A3A"), new("shirley", "Shirley Temple", Shelf.Fresh, "rp_highball", "grenadine 20, gingerale 210, lime 10", IceStraw | Top.Garnish, Pour: .10f), new("sunsetfizz", "Sunset fizz", Shelf.Fresh, "rp_soda", "raspberry 40, orange 120, passion 60, soda 100", IceStraw | Top.Slices | Top.Umbrella, Pour: .10f, Slice: "F08A1C", Straw: "E8641E"), new("cucumber", "Cucumber cooler", Shelf.Fresh, "rp_soda", "cucumber 120, lime 25, soda 190", IceStraw | Top.Mint, Straw: "2F7A3A"), new("watermelon", "Watermelon crush", Shelf.Fresh, "rp_soda", "watermelon 240, lime 25, soda 70", IceStraw | Top.Mint, Straw: "2F7A3A"),
        new("mangosmoothie", "Mango smoothie", Shelf.Fresh, "rp_shake", "mango 220, milk 60, orange 60", Top.Straw | Top.Mint, Straw: "F2B81C"), new("berrysmoothie", "Berry smoothie", Shelf.Fresh, "rp_shake", "blueberry 90, strawberry 110, milk 130", Top.Straw | Top.Mint, Straw: "7A5AA8"), new("ojuice", "Orange juice", Shelf.Fresh, "rp_highball", "orange 250", IceStraw | Top.Garnish, Slice: "F08A1C", Straw: "E8641E"), new("applejuice", "Apple juice", Shelf.Fresh, "rp_highball", "apple 250", Top.Ice), new("waterglass", "Water", Shelf.Fresh, "rp_soda", "water 330", Top.Ice | Top.Slices), new("warmmilk", "Warm milk and honey", Shelf.Fresh, "rp_mug", "milk 270, honey 14", Hot: true),
        // ---- the house's own
        new("costasunrise", "Costa del Sol Sunrise", Shelf.House, "rp_soda", "grenadine 25, orange 110, peach 60, champagne 130", IceStraw | Top.Slices | Top.Umbrella, Pour: .08f, Slice: "F08A1C", Straw: "E8641E"), new("snowdrift", "Coerthan Snowdrift", Shelf.House, "rp_shake", "blueliqueur 50, coconut 170, vodka 40, milk 80", Top.Straw | Top.Cream, Straw: "4AA3DC"), new("shroudcooler", "Black Shroud Cooler", Shelf.House, "rp_soda", "melonliqueur 40, gin 25, cucumber 60, lime 25, tonic 170", IceStraw | Top.Mint | Top.Slices, Slice: "9CCB3B", Straw: "2F7A3A"), new("thanalangold", "Thanalan Gold", Shelf.House, "rp_rocks", "whiskey 45, honey 15, passion 15, lemon 15", Top.Ice | Top.Garnish | Top.Salt, Slice: "F08A1C", Full: .70f),
        new("limsangrog", "Limsan Grog", Shelf.House, "rp_mug", "darkrum 60, hotwater 170, lemon 20, honey 18", Top.Stick, Hot: true), new("mooglemilk", "Moogle Milkshake", Shelf.House, "rp_shake", "icecream 230, milk 110, strawberry 14", Top.Straw | Top.Cream | Top.Cherry, Drizzle: "E86A92", Straw: "E25A80"), new("chocobofloat", "Chocobo Float", Shelf.House, "rp_shake", "banana 60, pineapple 70, creamsoda 170, icecream 50", Top.Straw | Top.Cream | Top.Umbrella, Drizzle: "E0980E", Straw: "F2C81C"), new("aetherfizz", "Aether Fizz", Shelf.House, "rp_highball", "raspberry 24, blueliqueur 40, gin 25, tonic 130", IceStraw | Top.Garnish, Pour: .10f, Straw: "7A5AA8"),
    };
    /// <summary>How hot a thing goes in: 1 off the boil.</summary>
    internal static float Heat(string thing) => thing switch {
        "espresso" or "coffee" or "blacktea" or "greentea" or "herbtea" or "fruittea" or "mintea" or "chai" or "matcha" or "cocoa" or "whitecocoa" or "hotwater" => 1, "foam" => .8f, _ => 0 };
    internal static Recipe? Find(string id) => All.FirstOrDefault(r => r.Id == id);

    // ---- made
    /// <summary>A drink as it stands in a glass: what's in it, how strong, what's on it, how it's painted.</summary>
    internal sealed record Made(RpMix Mix, float Fill, float Strength, Top Tops, DrinkDress Dress);
    /// <summary>What a pot, a jug or a cup that's shut comes with.</summary>
    internal static readonly Dictionary<string, string> Starts = new() { ["rp_coffeepot"] = "coffee", ["rp_teapot"] = "blacktea", ["rp_milkjug"] = "milk", ["rp_togo"] = "coffee", ["rp_mug"] = "coffee", ["rp_cup"] = "espresso", ["rp_espresso"] = "espresso", ["rp_teacup"] = "blacktea", ["rp_latte"] = "milk", ["rp_iced"] = "coldbrew", ["rp_soda"] = "lemonade", ["rp_shake"] = "icecream", ["rp_syrup"] = "grenadine", ["rp_juice"] = "orange", ["rp_sake"] = "sake" };
    /// <summary>Its colour half way up (linear): what the rest of the plugin takes for the colour of it.</summary>
    internal static Vector3 Middle(RpMix mix) => L(mix.Colour(.5f));
    /// <summary>Can't be seen through: milky, or as dark as coffee. (Its glass's other set of pictures.)</summary>
    internal static bool Thick(RpMix mix) => mix.Cloud(.5f) > .35f || RpMix.Lab(RpMix.Linear(mix.Colour(.5f))).X < .42f;
    /// <summary>How much a thin stream of it hides what's behind it: milk, juice, a syrup as dark as coffee. Clear: not at all.</summary>
    internal static float Clouds(RpMix mix) => Math.Clamp(MathF.Pow(mix.Cloud(.5f), .7f) + .5f * Math.Clamp((.45f - RpMix.Lab(RpMix.Linear(mix.Colour(.5f))).X) / .20f, 0, 1), 0, 1);
    private static Vector3 L(Vector3 s) => new(MathF.Pow(s.X, 2.2f), MathF.Pow(s.Y, 2.2f), MathF.Pow(s.Z, 2.2f));
    private static Vector3 Lh(string hex, Vector3 or) => hex.Length == 6 ? L(C(hex)) : or;
    /// <summary>What's in it brought to the size of the glass (<paramref name="holds"/> ml): a bigger glass, more of everything.</summary>
    internal static Made Make(Recipe r, PropRig rig, float holds) {
        var all = 0f; foreach(var (_, ml) in r.In()) all += ml;
        var by = holds * r.Full / MathF.Max(all, 1);
        var mix = new RpMix(); var strong = 0f; var had = 0f;
        foreach(var (id, ml) in r.In()) {
            var t = Things[id];
            mix.Pour(t.Drink, ml * by, r.Pour);
            strong = RpStrength.Mixed(had, strong, ml * by, t.Strength); had += ml * by;
        }
        if(r.Pour >= 1) mix.Stir(12);
        return new(mix, Math.Clamp(had / holds, 0, 1), strong, r.Tops & GlassTops.Can(rig), new(r.Froth / 1000, L(C(r.Foam)), r.Art, Lh(r.Slice, DrinkDress.Usual.Slice), Lh(r.Drizzle, DrinkPaint.White), Lh(r.Straw, DrinkDress.Usual.Straw), r.Hot));
    }
    /// <summary>One more thing in a glass there is: poured from low down it stays on what's there, or under it.</summary>
    internal static float Add(RpMix mix, float strength, string thing, float ml, bool slowly) { var t = Things[thing]; var s = RpStrength.Mixed(mix.Ml, strength, ml, t.Strength); mix.Pour(t.Drink, ml, slowly ? .05f : 1); return s; }

    // ---- told to a pair, in a word: what it's made from and what's on it - or, not made from anything, all that
    internal static string Say(Prop p) {
        if(p.Rig.Kind != "drink" || p.Rig.Tops.Length == 0 && p.Rig.Straw.Length == 0) return string.Empty;
        static string H(Vector3 l) { static int B(float v) => (int)MathF.Round(255 * Math.Clamp(MathF.Pow(MathF.Max(v, 0), 1 / 2.2f), 0, 1)); return $"{B(l.X):x2}{B(l.Y):x2}{B(l.Z):x2}"; }
        var d = p.Dress;
        return p.Recipe.Length > 0 ? $"{p.Recipe}|{(int)p.Tops}|{(int)d.Art}" + (p.Fill > 0 && p.Inside.Layers > 1 && p.Inside.Stirred > .9f && Find(p.Recipe) is { Pour: < 1 } ? "|s" : string.Empty) :
            FormattableString.Invariant($"|{(int)p.Tops}|{(int)d.Art}|{d.Froth * 1000:0.#}|{H(d.Foam)}|{H(d.Slice)}|{H(d.Drizzle)}|{H(d.Straw)}|{(d.Hot ? 1 : 0)}|{p.Inside.Cloud(.5f):0.##}|{p.Inside.Fizz:0.##}") + (p.Fill > 0 && p.Inside.Layers > 1 && p.Inside.Stirred < .9f ? "|" + p.Inside.Tell() : string.Empty);
    }
    internal static void Hear(PropScene scene, Prop p, string said, float fill, Vector3 liquid) {
        var w = said.Split('|');
        if(w.Length < 3 || !int.TryParse(w[1], out var tops) || !int.TryParse(w[2], out var art) || art is < 0 or > 3) return;
        var on = (Top)tops;
        if(w[0].Length > 0) {
            if(p.Recipe != w[0] && (Find(w[0]) is not { } r || !scene.Make(p.Owner, p.Id, r))) return;
            p.Fill = Math.Clamp(fill, 0, 1);
            if(w.Length > 3 && w[3] == "s" && p.Fill > 0) { p.Inside.Stir(4); p.Liquid = p.Mixed = Middle(p.Mix); }   // (stirred since it was made)
            scene.Dress(p.Id, on, p.Dress with { Art = (Art)art });
            return;
        }
        static float F(string s, float most) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) ? Math.Clamp(v, 0, most) : 0;
        static Vector3 X(string s) => s.Length == 6 && s.All(Uri.IsHexDigit) ? L(C(s)) : Vector3.One;
        if(w.Length < 11) return;
        (p.Recipe, p.Liquid) = (string.Empty, liquid);
        p.Mix = RpMix.Full(new(new(MathF.Pow(liquid.X, 1 / 2.2f), MathF.Pow(liquid.Y, 1 / 2.2f), MathF.Pow(liquid.Z, 1 / 2.2f)), F(w[9], 1), F(w[10], 1)), MathF.Max(p.Capacity * fill, .1f)); p.Mixed = liquid;
        if(w.Length > 11 && RpMix.Told(w[11]) is { } layers) { p.Mix = layers; if(fill > 0) p.Mix.Be(p.Capacity * fill); }
        scene.Dress(p.Id, on, new(F(w[3], 40) / 1000, X(w[4]), (Art)art, X(w[5]), X(w[6]), X(w[7]), w[8] == "1"));
    }
}
