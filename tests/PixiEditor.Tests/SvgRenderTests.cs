using Avalonia.Headless.XUnit;
using Drawie.Backend.Core;
using Drawie.Backend.Core.Bridge;
using Drawie.Backend.Core.Surfaces;
using Drawie.Backend.Core.Surfaces.PaintImpl;
using Drawie.Numerics;
using PixiEditor.ChangeableDocument.Changeables;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes;
using PixiEditor.Models.IO;
using PixiEditor.ViewModels;
using PixiEditor.ViewModels.Document;

namespace PixiEditor.Tests;

public class SvgRenderTests : FullPixiEditorTest
{
    private readonly ITestOutputHelper _testOutputHelper;

    public SvgRenderTests(ITestOutputHelper testOutputHelper)
    {
        _testOutputHelper = testOutputHelper;
    }

    [AvaloniaFact]
    public void TestSvgRenderingWithPngComparison()
    {
        if (!DrawingBackendApi.Current.IsHardwareAccelerated)
        {
            _testOutputHelper.WriteLine("Skipping the test because hardware acceleration is not enabled.");
            return;
        }

        // Load svg from /TestFiles/SvgRenderTests/*.svg
        // Load respective png from /TestFiles/SvgRenderTests/*.png
        // Render svg using PixiEditor's rendering engine

        string[] svgFiles = Directory.GetFiles(Path.Combine("TestFiles", "SvgRenderTests"), "*.svg");
        string[] pngFiles = Directory.GetFiles(Path.Combine("TestFiles", "SvgRenderTests"), "*.png");

        HashSet<string> failedFiles = new HashSet<string>();

        foreach (var svgFile in svgFiles)
        {
            string pngFile = Path.ChangeExtension(svgFile, ".png");

            if (!File.Exists(pngFile))
            {
                Assert.Fail($"No corresponding PNG file found for SVG file: {svgFile}");
            }

            var document = ViewModelMain.Current.FileSubViewModel.OpenFromPath(svgFile);

            Assert.NotNull(pngFile);

            var result = document.TryRenderWholeImage(0);

            Assert.True(result is { IsT1: true, AsT1: not null }); // Check if rendering was successful

            using var image = result.AsT1;

            using var snapshot = image.DrawingSurface.Snapshot();
            using var encoded = snapshot.Encode();

            using var renderedToCompare = Surface.Load(encoded.AsSpan().ToArray());

            using var toCompareTo = Importer.ImportImage(pngFile, document.SizeBindable);

            Assert.NotNull(toCompareTo);

            VecI size = document.SizeBindable;
            Assert.Equal(size, toCompareTo.Size);

            bool matches = RenderTests.PixelCompare(renderedToCompare, toCompareTo);

            if (!matches)
            {
                var tmp = Path.Combine(Paths.TempFilesPath, "SvgRenderTestFailures");
                Directory.CreateDirectory(tmp);
                string renderedPath = Path.Combine(tmp, Path.GetFileNameWithoutExtension(svgFile) + ".png");
                string expectedPath = Path.Combine(tmp, Path.GetFileNameWithoutExtension(svgFile) + "_expected.png");
                renderedToCompare.SaveTo(renderedPath);
                toCompareTo.SaveTo(expectedPath);

                using Surface diff = Surface.ForDisplay(size);
                diff.DrawingSurface.Canvas.DrawSurface(toCompareTo.DrawingSurface, 0, 0);
                using var paint = new Paint
                {
                    BlendMode = BlendMode.DstOut,
                };
                diff.DrawingSurface.Canvas.DrawSurface(renderedToCompare.DrawingSurface, 0, 0, paint);
                string diffPath = Path.Combine(tmp, Path.GetFileNameWithoutExtension(svgFile) + "_diff.png");
                diff.SaveTo(diffPath);

                _testOutputHelper.WriteLine($"SVG rendering mismatch for file: {svgFile}");
                _testOutputHelper.WriteLine($"Rendered image saved to: {renderedPath}");
            }

            if (!matches)
            {
                failedFiles.Add(svgFile);
            }
        }

        Assert.True(failedFiles.Count == 0, "Rendered SVG does not match the expected PNG for files: " + string.Join(", ", failedFiles));
    }

    [AvaloniaFact]
    public void TestThatSvgFiltersAreRenderedInsideNestedDocument()
    {
        string svgFile = Path.Combine("TestFiles", "SvgRenderTests", "shadow.svg");
        var svgDocument = ViewModelMain.Current.FileSubViewModel.OpenFromPath(svgFile);
        VecI size = svgDocument.SizeBindable;

        var hostDocument = DocumentViewModel.Build(builder => builder
            .WithSize(size)
            .WithSrgbColorBlending(true)
            .WithGraph(graph =>
            {
                graph.WithNodeOfType<NestedDocumentNode>(out int nestedId)
                    .WithInputValues(new Dictionary<string, object>
                    {
                        {
                            NestedDocumentNode.DocumentPropertyName,
                            new DocumentReference(null, svgDocument.Id,
                                svgDocument.AccessInternalReadOnlyDocument().Clone())
                        }
                    });
                graph.WithOutputNode(nestedId, RenderNode.OutputPropertyName);
            }));

        using var expected = svgDocument.TryRenderWholeImage(0).AsT1;
        using var actual = hostDocument.TryRenderWholeImage(0).AsT1;

        Assert.True(RenderTests.PixelCompare(actual, expected),
            "SVG with drop shadows should look the same when it is placed as a nested document.");
    }
}
