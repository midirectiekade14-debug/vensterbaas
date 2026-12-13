using System.Windows.Forms;

namespace Vensterbaas.Kern;

/// <summary>Maakt in het traymenu grijs wat de beheerder heeft vastgelegd.</summary>
public static class BeleidMenu
{
    public static void Pas(ToolStripItemCollection items, Beleid beleid)
    {
        foreach (var item in items.OfType<ToolStripMenuItem>())
        {
            var tekst = item.Text ?? "";
            if (beleid.Vast(tekst)) Grijs(item);
            else if (tekst == "Schermbeveiliging" && beleid.Vergrendeld)
            {
                // "Nu starten" wijzigt niets en blijft werken.
                foreach (var kind in item.DropDownItems.OfType<ToolStripMenuItem>())
                    if (!(kind.Text ?? "").Contains("nu starten", StringComparison.OrdinalIgnoreCase)) Grijs(kind);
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
