// SPDX-License-Identifier: Apache-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Dayperch.Core;

namespace Dayperch.App;

internal partial class PlanEditor
{
    private string[] _knownCategories = [];
    internal void SetCategoryChoices(string[] names) => _knownCategories = names;
    private void PickCategory(object sender, RoutedEventArgs e)
    {
        var categories = _categories ?? new CategoryMap();
        var menu = new ContextMenu { PlacementTarget = CategoryChoose };
        foreach (var key in categories.Keys(_knownCategories).Where(x => !categories.IsArchived(x) &&
            x.Length <= PlanStore.MaxCategory))
        {
            var label = categories.DisplayName(key);
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => Category.Text = label;
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = L.T("Settings.NoCategories"), IsEnabled = false });
        menu.IsOpen = true;
    }
}