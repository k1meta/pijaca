using Microsoft.EntityFrameworkCore;
using Shop.Api.Catalog;

namespace Shop.Api.Data;

// Demo catalog: 5 categories x 8 products. Runs from EF Core's UseSeeding hooks,
// which fire on Migrate()/EnsureCreated(); skips when categories already exist.
public static class SeedData
{
    public static void Seed(DbContext db)
    {
        if (db.Set<Category>().Any()) return;
        db.AddRange(Build());
        db.SaveChanges();
    }

    public static async Task SeedAsync(DbContext db, CancellationToken ct)
    {
        if (await db.Set<Category>().AnyAsync(ct)) return;
        db.AddRange(Build());
        await db.SaveChangesAsync(ct);
    }

    record Item(string Slug, string NameBs, string NameEn, string DescBs, string DescEn, decimal PriceKm, string[] Colors);

    static readonly string[] ClothingSizes = ["S", "M", "L", "XL"];
    static readonly string[] ShoeSizes = ["40", "41", "42", "43", "44", "45"];

    static List<Category> Build()
    {
        var productNo = 0;

        Category Cat(string slug, string bs, string en, string[]? sizes, Item[] items) => new()
        {
            Slug = slug,
            NameBs = bs,
            NameEn = en,
            Products = items.Select(i =>
            {
                productNo++;
                var basePrice = (long)(i.PriceKm * 100);
                var variants = new List<ProductVariant>();
                var sizeList = sizes ?? new string?[] { null };
                foreach (var color in i.Colors)
                foreach (var size in sizeList)
                {
                    var v = variants.Count;
                    variants.Add(new ProductVariant
                    {
                        Sku = $"PJ{productNo:000}-{color[..3].ToUpperInvariant()}" + (size is null ? "" : $"-{size}"),
                        Size = size,
                        Color = color,
                        // Larger jackets cost a bit more: shows a variant price override in the UI.
                        PriceOverrideFening = slug == "jakne" && size == "XL" ? basePrice + 1000 : null,
                        // Deterministic stock with some zeros, so "out of stock" shows up in the demo.
                        Stock = (productNo * 5 + v * 3) % 9,
                    });
                }
                return new Product
                {
                    Slug = i.Slug,
                    NameBs = i.NameBs,
                    NameEn = i.NameEn,
                    DescriptionBs = i.DescBs,
                    DescriptionEn = i.DescEn,
                    PriceFening = basePrice,
                    Variants = variants,
                    Images = [new ProductImage { Url = $"/img/{slug}.svg", SortOrder = 0 }],
                };
            }).ToList(),
        };

        return
        [
            Cat("jakne", "Jakne", "Jackets", ClothingSizes,
            [
                new("skijaska-jakna-alpina", "Skijaška jakna Alpina", "Alpina Ski Jacket",
                    "Topla skijaška jakna s vodootpornom membranom 20.000 mm, sintetičkom izolacijom i snježnom suknjom. Ventilacijski otvori ispod ruku.",
                    "Warm ski jacket with a 20,000 mm waterproof membrane, synthetic insulation and a powder skirt. Underarm vents.",
                    289.90m, ["red", "black"]),
                new("skijaska-jakna-bjelasnica", "Skijaška jakna Bjelašnica", "Bjelašnica Ski Jacket",
                    "Izolirana skijaška jakna za hladne dane na stazi, s džepom za ski-pass i kapuljačom za kacigu.",
                    "Insulated ski jacket for cold days on the slopes, with a ski-pass pocket and a helmet-compatible hood.",
                    349.90m, ["navy", "white"]),
                new("pernata-jakna-vlasic", "Pernata jakna Vlašić", "Vlašić Down Jacket",
                    "Lagana pernata jakna punjena guščjim perjem 700 FP. Pakuje se u vlastiti džep.",
                    "Lightweight down jacket filled with 700 FP goose down. Packs into its own pocket.",
                    239.90m, ["black", "olive"]),
                new("softshell-jakna-trebevic", "Softshell jakna Trebević", "Trebević Softshell Jacket",
                    "Rastezljiva softshell jakna otporna na vjetar, za planinarenje i brze uspone.",
                    "Stretchy, windproof softshell jacket for hiking and fast ascents.",
                    159.90m, ["grey", "blue"]),
                new("kisna-jakna-una", "Kišna jakna Una", "Una Rain Jacket",
                    "Vodootporna kišna jakna s lijepljenim šavovima i podesivom kapuljačom.",
                    "Waterproof rain jacket with taped seams and an adjustable hood.",
                    129.90m, ["yellow", "navy"]),
                new("flis-jakna-igman", "Flis jakna Igman", "Igman Fleece Jacket",
                    "Mekana i topla flis jakna, idealna kao srednji sloj ili za šetnju po gradu.",
                    "Soft, warm fleece jacket, ideal as a mid layer or for walks around town.",
                    89.90m, ["grey", "green"]),
                new("vjetrovka-prenj", "Vjetrovka Prenj", "Prenj Windbreaker",
                    "Ultralagana vjetrovka od 120 g koja stane u džep.",
                    "Ultralight 120 g windbreaker that fits in a pocket.",
                    99.90m, ["orange", "black"]),
                new("zimska-parka-sarajevo", "Zimska parka Sarajevo", "Sarajevo Winter Parka",
                    "Duga topla parka s krznenim obrubom kapuljače, za najhladnije gradske dane.",
                    "Long, warm parka with a faux-fur hood trim, for the coldest days in the city.",
                    279.90m, ["olive", "black"]),
            ]),
            Cat("majice", "Majice", "Shirts & tops", ClothingSizes,
            [
                new("termo-majica-merino", "Termo majica Merino", "Merino Base Layer Top",
                    "Termo majica od merino vune koja grije i kad je vlažna i ne zadržava mirise.",
                    "Merino wool base layer that stays warm when damp and resists odours.",
                    89.90m, ["black", "grey"]),
                new("majica-kratki-rukav-drina", "Majica kratkih rukava Drina", "Drina T-Shirt",
                    "Pamučna majica kratkih rukava od organskog pamuka.",
                    "Short-sleeve T-shirt made of organic cotton.",
                    34.90m, ["white", "navy", "green"]),
                new("tehnicka-majica-maglic", "Tehnička majica Maglić", "Maglić Tech Tee",
                    "Brzosušeća tehnička majica za trčanje i planinarenje.",
                    "Quick-drying technical tee for running and hiking.",
                    49.90m, ["blue", "orange"]),
                new("majica-dugi-rukav-romanija", "Majica dugih rukava Romanija", "Romanija Long Sleeve",
                    "Majica dugih rukava s UV zaštitom UPF 50+.",
                    "Long-sleeve top with UPF 50+ sun protection.",
                    54.90m, ["grey", "red"]),
                new("dukserica-kapuljaca-jahorina", "Dukserica s kapuljačom Jahorina", "Jahorina Hoodie",
                    "Topla dukserica s kapuljačom i džepom tipa klokan.",
                    "Warm hoodie with a kangaroo pocket.",
                    79.90m, ["grey", "navy"]),
                new("flanelska-kosulja-konjuh", "Flanelska košulja Konjuh", "Konjuh Flannel Shirt",
                    "Karirana flanelska košulja od debelog pamuka.",
                    "Checked flannel shirt in heavy cotton.",
                    69.90m, ["red", "green"]),
                new("polo-majica-neretva", "Polo majica Neretva", "Neretva Polo",
                    "Klasična polo majica od pique pamuka.",
                    "Classic polo shirt in pique cotton.",
                    44.90m, ["white", "navy"]),
                new("termo-majica-zenska-treskavica", "Ženska termo majica Treskavica", "Women's Treskavica Base Layer",
                    "Ženska termo majica uskog kroja za skijanje i zimske ture.",
                    "Women's slim-fit base layer for skiing and winter tours.",
                    74.90m, ["black", "blue"]),
            ]),
            Cat("hlace", "Hlače", "Trousers", ClothingSizes,
            [
                new("skijaske-hlace-alpina", "Skijaške hlače Alpina", "Alpina Ski Pants",
                    "Izolirane skijaške hlače s vodootpornom membranom i štitnicima na nogavicama.",
                    "Insulated ski pants with a waterproof membrane and kick patches.",
                    199.90m, ["black", "red"]),
                new("planinarske-hlace-cvrsnica", "Planinarske hlače Čvrsnica", "Čvrsnica Hiking Pants",
                    "Izdržljive planinarske hlače s ojačanim koljenima i puno džepova.",
                    "Durable hiking pants with reinforced knees and plenty of pockets.",
                    119.90m, ["grey", "olive"]),
                new("softshell-hlace-visocica", "Softshell hlače Visočica", "Visočica Softshell Pants",
                    "Softshell hlače otporne na vjetar za zimsko planinarenje.",
                    "Windproof softshell pants for winter hiking.",
                    129.90m, ["black"]),
                new("kisne-hlace-una", "Kišne hlače Una", "Una Rain Pants",
                    "Lagane kišne hlače s patentom duž nogavice, oblače se preko cipela.",
                    "Lightweight rain pants with full side zips, go on over boots.",
                    89.90m, ["black", "navy"]),
                new("termo-helanke-merino", "Termo helanke Merino", "Merino Base Layer Leggings",
                    "Termo helanke od merino vune kao prvi sloj ispod skijaških hlača.",
                    "Merino wool leggings as a base layer under ski pants.",
                    79.90m, ["black"]),
                new("kratke-hlace-sutjeska", "Kratke hlače Sutjeska", "Sutjeska Shorts",
                    "Brzosušeće kratke hlače za ljetne ture.",
                    "Quick-drying shorts for summer hikes.",
                    49.90m, ["beige", "olive"]),
                new("zip-off-hlace-zelengora", "Zip-off hlače Zelengora", "Zelengora Convertible Pants",
                    "Hlače s odvojivim nogavicama, dvije u jednima.",
                    "Pants with zip-off legs, two in one.",
                    109.90m, ["beige", "grey"]),
                new("trenerka-bjelasnica", "Trenerka Bjelašnica", "Bjelašnica Track Pants",
                    "Udobna pamučna trenerka za odmor nakon staze.",
                    "Comfortable cotton track pants for après-ski.",
                    59.90m, ["grey", "navy"]),
            ]),
            Cat("obuca", "Obuća", "Footwear", ShoeSizes,
            [
                new("planinarske-cipele-maglic", "Planinarske cipele Maglić", "Maglić Hiking Boots",
                    "Kožne planinarske cipele s vodootpornom membranom i Vibram đonom.",
                    "Leather hiking boots with a waterproof membrane and a Vibram sole.",
                    229.90m, ["brown"]),
                new("zimske-cizme-vlasic", "Zimske čizme Vlašić", "Vlašić Winter Boots",
                    "Tople zimske čizme s izolacijom do -30 °C.",
                    "Warm winter boots insulated down to -30 °C.",
                    199.90m, ["black"]),
                new("trail-tenisice-trebevic", "Trail tenisice Trebević", "Trebević Trail Runners",
                    "Lagane tenisice za trail trčanje s agresivnim đonom.",
                    "Lightweight trail running shoes with an aggressive outsole.",
                    169.90m, ["blue", "orange"]),
                new("sandale-neretva", "Sandale Neretva", "Neretva Sandals",
                    "Sportske sandale za vodu i ljetne šetnje.",
                    "Sport sandals for water and summer walks.",
                    69.90m, ["black", "beige"]),
                new("vodootporne-cipele-una", "Vodootporne cipele Una", "Una Waterproof Shoes",
                    "Niske vodootporne cipele za kišne dane u gradu i prirodi.",
                    "Low-cut waterproof shoes for rainy days in town and outdoors.",
                    179.90m, ["grey"]),
                new("papuce-za-kolibu", "Papuče za kolibu", "Hut Slippers",
                    "Tople vunene papuče za planinarski dom.",
                    "Warm wool slippers for the mountain hut.",
                    39.90m, ["grey", "red"]),
                new("cizme-za-snijeg-jahorina", "Čizme za snijeg Jahorina", "Jahorina Snow Boots",
                    "Visoke čizme za duboki snijeg s gamašnom manžetom.",
                    "Tall snow boots with a gaiter cuff for deep snow.",
                    159.90m, ["black", "white"]),
                new("lagane-cipele-prenj", "Lagane planinarske cipele Prenj", "Prenj Light Hikers",
                    "Lagane cipele za brze ture po kamenitom terenu.",
                    "Light hiking shoes for fast tours on rocky terrain.",
                    149.90m, ["grey", "green"]),
            ]),
            Cat("oprema", "Oprema", "Gear", null,
            [
                new("ruksak-30l-maglic", "Ruksak 30 L Maglić", "Maglić 30 L Backpack",
                    "Dnevni ruksak od 30 litara s ventiliranim leđima i navlakom za kišu.",
                    "30-litre daypack with a ventilated back panel and a rain cover.",
                    129.90m, ["black", "green"]),
                new("ruksak-50l-cvrsnica", "Ruksak 50 L Čvrsnica", "Čvrsnica 50 L Backpack",
                    "Ruksak od 50 litara za višednevne ture, podesiv sistem nošenja.",
                    "50-litre pack for multi-day trips with an adjustable carry system.",
                    219.90m, ["blue", "grey"]),
                new("kapa-merino-igman", "Merino kapa Igman", "Igman Merino Beanie",
                    "Topla kapa od merino vune.",
                    "Warm merino wool beanie.",
                    29.90m, ["black", "red", "grey"]),
                new("skijaske-rukavice-alpina", "Skijaške rukavice Alpina", "Alpina Ski Gloves",
                    "Vodootporne skijaške rukavice s izolacijom i kožnim dlanom.",
                    "Waterproof insulated ski gloves with a leather palm.",
                    69.90m, ["black"]),
                new("termos-boca-trebevic", "Termos boca 1 L Trebević", "Trebević 1 L Vacuum Flask",
                    "Termos boca od nehrđajućeg čelika, drži čaj toplim 24 sata.",
                    "Stainless steel vacuum flask that keeps tea hot for 24 hours.",
                    49.90m, ["black", "green"]),
                new("stapovi-vranica", "Štapovi za planinarenje Vranica", "Vranica Trekking Poles",
                    "Teleskopski karbonski štapovi za planinarenje, par.",
                    "Telescopic carbon trekking poles, pair.",
                    89.90m, ["black"]),
                new("skijaske-naocale-jahorina", "Skijaške naočale Jahorina", "Jahorina Ski Goggles",
                    "Skijaške naočale s dvostrukim staklom protiv magljenja.",
                    "Ski goggles with an anti-fog double lens.",
                    119.90m, ["black", "white"]),
                new("vreca-za-spavanje-zelengora", "Vreća za spavanje Zelengora", "Zelengora Sleeping Bag",
                    "Vreća za spavanje za tri sezone, komforna temperatura 0 °C.",
                    "Three-season sleeping bag, comfort rating 0 °C.",
                    179.90m, ["green", "blue"]),
            ]),
        ];
    }
}
