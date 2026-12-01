namespace ChickenCorner.Data;

public record MenuItem(string Id, string Name, string Description, decimal Price, string Category, bool HasFlavor, string Emoji);

public static class Menu
{
    public static readonly string[] Flavors =
    {
        "Log Lava", "Trace Heat", "Purple Haze BBQ", "Bits Original Hot", "Lemon Pepper",
        "Garlic Parmesan", "Mango Habanero", "Plain Jane"
    };

    public static readonly IReadOnlyList<MenuItem> Items = new List<MenuItem>
    {
        new("wings-6",  "6 Classic Wings",  "Bone-in wings tossed in your flavor.", 8.99m,  "Wings", true, "🍗"),
        new("wings-10", "10 Classic Wings", "Bone-in wings tossed in your flavor.", 13.99m, "Wings", true, "🍗"),
        new("wings-20", "20 Classic Wings", "Party-size bone-in wings.",            25.99m, "Wings", true, "🍗"),
        new("bone-8",   "8 Boneless Wings", "Crispy all-white-meat boneless wings.", 9.49m, "Boneless", true, "🍖"),
        new("bone-15",  "15 Boneless Wings","Crispy all-white-meat boneless wings.", 15.99m,"Boneless", true, "🍖"),
        new("tenders-5","5 Crispy Tenders", "Hand-breaded tenders with a dip.",     10.49m, "Tenders", false, "🐔"),
        new("combo-10", "Bits Combo",       "10 wings, fries, veggie sticks, drink.",19.99m,"Combos", true, "🎉"),
        new("fries",    "Seasoned Fries",   "Crinkle-cut with Cajun seasoning.",    3.49m,  "Sides", false, "🍟"),
        new("corn",     "Cajun Fried Corn", "Sweet corn, fried and seasoned.",      3.99m,  "Sides", false, "🌽"),
        new("veggie",   "Veggie Sticks",    "Celery and carrots.",                  1.99m,  "Sides", false, "🥕"),
        new("ranch",    "Ranch Dip",        "Cool house-made ranch.",               0.99m,  "Sides", false, "🥣"),
        new("lemonade", "Purple Lemonade",  "Fresh-squeezed, a little purple.",     2.99m,  "Drinks", false, "🥤"),
        new("soda",     "Fountain Drink",   "Free refills (not really).",           2.49m,  "Drinks", false, "🥤"),
    };

    public static MenuItem? Find(string id) => Items.FirstOrDefault(i => i.Id == id);
    public const decimal TaxRate = 0.08m;
    public const int PointsPerDollar = 10;
    public const int WelcomeBonusPoints = 100;
}
