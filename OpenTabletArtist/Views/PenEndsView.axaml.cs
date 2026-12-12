using Avalonia.Controls;
using OpenTabletArtist.Controls;

namespace OpenTabletArtist.Views;

/// <summary>
/// The pen page's basics tab, top half: the pen picture with a line from the nib to the tip's column and from the
/// eraser to the eraser's. The only logic here is the breakpoint the buttons tab uses: wide enough, the two columns
/// sit side by side and the picture draws its lines; too narrow, they stack and the lines go.
/// </summary>
public partial class PenEndsView : UserControl
{
    /// <summary>Two columns, tip and eraser.</summary>
    private const int ColumnCount = 2;

    public PenEndsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Relayout();
    }

    private void Relayout()
    {
        double width = Bounds.Width;
        Diagram.ShowConnectors = width > 0 && PenDiagramGeometry.IsSideBySide(width, ColumnCount);
    }
}
