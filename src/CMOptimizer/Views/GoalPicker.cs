using System;
using System.Linq;
using System.Windows.Controls;
using CMOptimizer.Controls;
using CMOptimizer.Services;

namespace CMOptimizer.Views
{
    /// <summary>"Para que você usa este PC?": um cartão por objetivo. Aparece na primeira abertura e no Turbo.</summary>
    public sealed class GoalPicker : ContentControl
    {
        private static int _next;
        private readonly Tiles _tiles = new() { Min = 560, Gap = 8 };
        private bool _filling;

        public event Action<string>? Picked;
        public string Selected { get; private set; } = "";

        public GoalPicker()
        {
            Focusable = false;
            Content = _tiles;
            var group = "objetivo" + _next++;
            foreach (var g in TurboPlan.Goals)
            {
                var b = new RadioButton { Content = g.Title, GroupName = group, CommandParameter = g.Id };
                b.SetResourceReference(StyleProperty, "GoalTile");
                Ui.SetIcon(b, g.Icon);
                Ui.SetCaption(b, g.Text);
                System.Windows.Automation.AutomationProperties.SetName(b, g.Title + ". " + g.Text);
                b.Checked += (_, _) => { Selected = g.Id; if (!_filling) Picked?.Invoke(g.Id); };
                _tiles.Children.Add(b);
            }
        }

        public void Select(string goal)
        {
            _filling = true;
            Selected = goal;
            foreach (var b in _tiles.Children.OfType<RadioButton>()) b.IsChecked = (string)b.CommandParameter == goal;
            _filling = false;
        }
    }
}
