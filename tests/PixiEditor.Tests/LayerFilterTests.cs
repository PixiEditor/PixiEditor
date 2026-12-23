using ChunkyImageLib.DataHolders;
using Drawie.Backend.Core;
using Drawie.Backend.Core.ColorsImpl;
using Drawie.Backend.Core.Surfaces;
using Drawie.Backend.Core.Surfaces.ImageData;
using Drawie.Backend.Core.Surfaces.PaintImpl;
using Drawie.Numerics;
using PixiEditor.ChangeableDocument.Changeables.Graph;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes.FilterNodes;
using PixiEditor.ChangeableDocument.Rendering;

namespace PixiEditor.Tests;

public class LayerFilterTests : PixiEditorTest
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestThatLayerShadowIsRendered(bool insideFolder)
    {
        VecI size = new VecI(8, 1);
        ColorSpace colorSpace = ColorSpace.CreateSrgb();

        var layer = new ImageLayerNode(size, colorSpace);
        var image = layer.GetLayerImageAtFrame(0);
        image.EnqueueDrawPixel(VecI.Zero, new Color(0, 0, 255, 255), BlendMode.Src);
        image.CommitChanges();

        var shadow = new ShadowNode();
        shadow.Offset.NonOverridenValue = new VecD(4, 0);
        shadow.Sigma.NonOverridenValue = VecD.Zero;
        shadow.Color.NonOverridenValue = new Color(255, 0, 0, 255);
        shadow.Output.ConnectTo(layer.Filters);

        var outputNode = new OutputNode();

        NodeGraph graph = new NodeGraph();
        graph.AddNode(shadow);
        graph.AddNode(layer);

        if (insideFolder)
        {
            var folder = new FolderNode();
            graph.AddNode(folder);
            layer.Output.ConnectTo(folder.Content);
            folder.Output.ConnectTo(outputNode.Input);
        }
        else
        {
            layer.Output.ConnectTo(outputNode.Input);
        }

        graph.AddNode(outputNode);

        using Surface output = Surface.ForProcessing(size, colorSpace);
        graph.Execute(new RenderContext(output.DrawingSurface.Canvas, 0, ChunkResolution.Full, size, size, colorSpace,
            SamplingOptions.Default, graph));

        Assert.Equal("#0000ff", output.GetSrgbPixel(VecI.Zero).ToRgbHex());
        Assert.Equal("#ff0000", output.GetSrgbPixel(new VecI(4, 0)).ToRgbHex());
    }
}
