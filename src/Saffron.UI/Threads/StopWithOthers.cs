using Microsoft.Maui.Controls;
using Saffron.Contracts.Windowing;

namespace Saffron.UI.Threads;

/// <summary>A card that is read by itself and has buttons: its own ring is not there while one of them has the keyboard, so that one ring says where that is.</summary>
internal sealed class StopWithOthers : Border, IHoldsStops
{
    public bool HoldsStops => true;
}
