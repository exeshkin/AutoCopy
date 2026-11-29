using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Autocopy
{
    /// <summary>Menus with the base contents: the one that opens at the cursor and the submenus of the tray menu.</summary>
    internal static class BaseMenu
    {
        /// <summary>The menu that opens at the cursor on a long right press.</summary>
        public static ContextMenuStrip CreateCursorMenu(IWin32Window owner, ActionController actions)
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            Fill(menu.Items, owner, actions, false);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem save = new ToolStripMenuItem(S.MenuSaveToBase);
            save.Click += delegate { actions.SaveToBase(); };
            menu.Items.Add(save);

            ToolStripMenuItem delete = new ToolStripMenuItem(S.MenuDeleteFromBase);
            Fill(delete.DropDownItems, owner, actions, true);
            menu.Items.Add(delete);
            return menu;
        }

        /// <summary>Fills a menu with the snippets: a click pastes the item, or deletes it when delete is true.</summary>
        public static void Fill(ToolStripItemCollection items, IWin32Window owner, ActionController actions, bool delete)
        {
            IList<SnippetItem> list = actions.Base.Items;
            if (list.Count == 0)
            {
                ToolStripMenuItem empty = new ToolStripMenuItem(S.BaseEmpty);
                empty.Enabled = false;
                items.Add(empty);
                return;
            }

            int number = 1;
            foreach (SnippetItem item in list)
            {
                SnippetItem captured = item;
                ToolStripMenuItem menuItem = new ToolStripMenuItem(delete ? item.Title : number.ToString() + ". " + item.Title);
                if (delete)
                {
                    menuItem.Click += delegate
                    {
                        if (MessageBox.Show(owner, S.DeleteConfirm(captured.Title), S.AppName, MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                        {
                            actions.Base.Delete(captured.Id);
                            actions.Base.Save();
                        }
                    };
                }
                else
                {
                    menuItem.Click += delegate { actions.PasteSnippet(captured); };
                }
                items.Add(menuItem);
                number++;
            }
        }
    }
}
