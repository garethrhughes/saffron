using System.Diagnostics.CodeAnalysis;
using UIKit;

namespace Saffron.App;

public static class Program
{
    // Info.plist names SceneDelegate only as a string, so the trimmer (on in every build here) would remove it
    // and UIKit would open an empty window with no scene delegate.
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(SceneDelegate))]
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}
