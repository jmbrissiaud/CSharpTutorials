using System;

namespace Mis.Channels;

public static class DishNames
{
    public const string SteakFrites = "Steak frites";
    public const string RisottoTruffe = "Risotto truffe";
    public const string Cabillaud = "Cabillaud";
    public const string BurgerMaison = "Burger maison";
    public const string EntreCote = "Entrecôte";
    public const string TagliatellesTruffe = "Tagliatelles truffe";
    public const string SaumonGrille = "Saumon grillé";
    public const string MenuDegustation = "Menu dégustation";
}

public static class DishCatalog
{
    public static TimeSpan GetPreparationDuration(string dish)
    {
        if (TryGetPreparationDuration(dish, out var duration))
        {
            return duration;
        }

        throw new ArgumentOutOfRangeException(nameof(dish), dish, "Unknown dish.");
    }

    public static bool TryGetPreparationDuration(string dish, out TimeSpan duration)
    {
        duration = dish switch
        {
            DishNames.SteakFrites => TimeSpan.FromMilliseconds(900),
            DishNames.RisottoTruffe => TimeSpan.FromMilliseconds(1400),
            DishNames.Cabillaud => TimeSpan.FromMilliseconds(1100),
            DishNames.BurgerMaison => TimeSpan.FromMilliseconds(800),
            DishNames.EntreCote => TimeSpan.FromMilliseconds(1600),
            DishNames.TagliatellesTruffe => TimeSpan.FromMilliseconds(1300),
            DishNames.SaumonGrille => TimeSpan.FromMilliseconds(1000),
            DishNames.MenuDegustation => TimeSpan.FromMilliseconds(1800),
            _ => TimeSpan.Zero
        };

        return duration > TimeSpan.Zero;
    }
}
