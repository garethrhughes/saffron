using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Tests.Support;

/// <summary>The thread's own rows, each told of a platform once it has its row.</summary>
internal sealed class LaidOutRows : IVirtualRowTemplate
{
    public object KeyOf(object row) => TranscriptRowTemplate.Instance.KeyOf(row);

    public double? GuessHeight(object row) => ((IVirtualRowTemplate)TranscriptRowTemplate.Instance).GuessHeight(row);

    public bool DrawsNothing(object row) => TranscriptRowTemplate.Instance.DrawsNothing(row);

    public View Create(object key)
    {
        View view = TranscriptRowTemplate.Instance.Create(key);
        view.BindingContextChanged += (_, _) => LaidOut.Attach(view);

        // What a row makes for the first that needs it, as a platform gives it its place when it is added.
        view.DescendantAdded += (_, args) =>
        {
            if (args.Element is View added)
            {
                LaidOut.Attach(added);
            }

            // A box that scrolls by itself goes where it is asked to.
            if (args.Element is IScrollViewController box)
            {
                box.ScrollToRequested += (_, asked) => box.SetScrolledPosition(asked.ScrollX, asked.ScrollY);
            }
        };
        return view;
    }
}
