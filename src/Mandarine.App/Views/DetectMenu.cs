using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Mandarine.Core;

namespace Mandarine.App.Views;

/// <summary>The "Détecter" button's menu: tick what to look for, then run. The choice is kept while Mandarine runs.</summary>
internal static class DetectMenu
{
    private static readonly (PersonalKind Kind, string Label)[] Kinds =
    [
        (PersonalKind.Identity, "Pièces d'identité (libellés, numéros, lignes machine)"),
        (PersonalKind.Email, "Adresses e-mail"),
        (PersonalKind.Numbers, "Téléphones, IBAN et longs numéros"),
        (PersonalKind.Dates, "Dates (naissance…)"),
        (PersonalKind.Address, "Adresses et codes postaux"),
        (PersonalKind.Names, "Noms (après Patient :, M., Mme…)"),
    ];

    public static PersonalKind Chosen { get; private set; } = PersonalKind.All;

    public static void Show(FrameworkElement anchor, Action run)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false };
        foreach (var (kind, label) in Kinds)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = (Chosen & kind) != 0, StaysOpenOnClick = true };
            item.Click += (_, _) => Chosen = item.IsChecked ? Chosen | kind : Chosen & ~kind;
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var go = new MenuItem { Header = "Lancer la détection", FontWeight = FontWeights.SemiBold };
        go.Click += (_, _) =>
        {
            if (Chosen != 0)
            {
                run();
            }
        };
        menu.Items.Add(go);
        menu.IsOpen = true;
    }
}
