using Drawie.Backend.Core.Numerics;
using Drawie.Backend.Core.Text;
using PixiEditor.ChangeableDocument.Changeables;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes.Shapes.Data;
using PixiEditor.ChangeableDocument.Changes.Text;
using PixiEditor.Tests;

namespace PixiEditor.ChangeableDocument.Tests;

public class ExtractSelectedTextTests : PixiEditorTest
{
    [Theory]
    [InlineData("test", 0, 2, false, "st", new[] { "te" })]
    [InlineData("test", 1, 3, false, "t", new[] { "es", "t" })]
    [InlineData("test", 2, 4, false, "te", new[] { "st" })]
    [InlineData("test", 0, 2, true, "st", new[] { "t", "e" })]
    [InlineData("ab\ncd", 0, 2, false, "cd", new[] { "ab" })]
    public void SelectedTextIsMovedToNewLayers(string text, int start, int end, bool extractEachCharacter,
        string expectedOriginal, string[] expectedExtracted)
    {
        using Document document = new();
        VectorLayerNode layer = AddTextLayer(document, text);
        TextVectorData textData = (TextVectorData)layer.EmbeddedShapeData!;
        Matrix3X3 originalMatrix = textData.TransformationMatrix;

        ExtractSelectedText_Change change = new(layer.Id, start, end, extractEachCharacter);

        Assert.True(change.InitializeAndValidate(document));
        change.Apply(document, true, out _);

        Assert.Equal(expectedOriginal, textData.Text.RawText);
        Assert.Equal(expectedExtracted.OrderBy(x => x),
            ExtractedTexts(document, layer).OrderBy(x => x));

        change.Revert(document);

        Assert.Equal(text, textData.Text.RawText);
        Assert.Equal(originalMatrix, textData.TransformationMatrix);
        Assert.Empty(ExtractedTexts(document, layer));
    }

    private static VectorLayerNode AddTextLayer(Document document, string text)
    {
        VectorLayerNode layer = new()
        {
            EmbeddedShapeData = new TextVectorData(new RichText(text, FontData.CreateDefault()))
        };
        document.NodeGraph.AddNode(layer);
        return layer;
    }

    private static IEnumerable<string> ExtractedTexts(Document document, VectorLayerNode original)
    {
        return document.NodeGraph.Nodes
            .OfType<VectorLayerNode>()
            .Where(x => x != original)
            .Select(x => ((TextVectorData)x.EmbeddedShapeData!).Text.RawText)
            .ToList();
    }
}
