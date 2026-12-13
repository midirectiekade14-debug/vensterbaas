using System.Windows.Forms;

namespace Vensterbaas.Kern;

/// <summary>Maakt in het traymenu grijs wat de beheerder heeft vastgelegd; werkt op de tekstsleutel (Name), dus in elke taal.</summary>
public static class BeleidMenu
{
    public static void Pas(ToolStripItemCollection items, Beleid beleid)
    {
        foreach (var item in items.OfType<ToolStripMenuItem>())
        {
            var sleutel = item.Name ?? "";
            if (beleid.Vast(sleutel)) Grijs(item);
            else if (sleutel == MenuSleutels.Schermbeveiliging && beleid.Vergrendeld)
            {
                // "Nu starten" wijzigt niets en blijft werken.
                foreach (var kind in item.DropDownItems.OfType<ToolStripMenuItem>())
                    if (kind.Name != MenuSleutels.SchermbeveiligingNu) Grijs(kind);
            }
            else Pas(item.DropDownItems, beleid);
        }
    }

    private static void Grijs(ToolStripMenuItem item)
    {
        item.Enabled = false;
        item.ToolTipText = Beleid.Tooltip;
    }
}
