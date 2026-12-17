using System.Globalization;
using ChunkyImageLib.Operations;
using Drawie.Backend.Core.Numerics;
using Drawie.Backend.Core.Text;
using Drawie.Numerics;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes;
using PixiEditor.ChangeableDocument.Changeables.Graph.Nodes.Shapes.Data;
using PixiEditor.ChangeableDocument.ChangeInfos.Structure;
using PixiEditor.ChangeableDocument.ChangeInfos.Vectors;
using PixiEditor.ChangeableDocument.Changes.NodeGraph;

namespace PixiEditor.ChangeableDocument.Changes.Text;

internal class ExtractSelectedText_Change : Change
{
    private readonly Guid memberId;
    private Guid[] newLayerIds;
    private bool extractEachCharacter = false;
    private int selectionStart;
    private int selectionEnd;
    private RichText? originalText = null;
    private List<(RichText text, VecD offset)>? subdivisions;
    private Dictionary<Guid, VecD> originalPositions = new Dictionary<Guid, VecD>();

    [GenerateMakeChangeAction]
    public ExtractSelectedText_Change(
        Guid memberId,
        int selectionStart,
        int selectionEnd,
        bool extractEachCharacter)
    {
        this.memberId = memberId;
        this.selectionStart = selectionStart;
        this.selectionEnd = selectionEnd;
        this.extractEachCharacter = extractEachCharacter;
    }

    public override bool InitializeAndValidate(Document target)
    {
        var node = target.FindNodeOrThrow<VectorLayerNode>(memberId);

        if (node.IsLocked)
        {
            return false;
        }

        if (node.EmbeddedShapeData is not TextVectorData textData)
        {
            return false;
        }

        int minStart = Math.Min(selectionStart, selectionEnd);
        int maxEnd = Math.Max(selectionStart, selectionEnd);

        selectionStart = minStart;
        selectionEnd = maxEnd;

        originalText = textData.Text.Clone();

        subdivisions = GetSubdivisions(selectionStart, selectionEnd, textData.Text, extractEachCharacter);

        subdivisions?.RemoveAll(x => x.text.RawText == "\n");

        if (subdivisions?.Count == 0)
        {
            subdivisions = null;
        }

        if (subdivisions != null)
        {
            newLayerIds = new Guid[subdivisions.Count - 1];

            for (int i = 0; i < newLayerIds.Length; i++)
            {
                newLayerIds[i] = Guid.NewGuid();
            }
        }

        return textData.Text.TextGlyphCount > 0 &&
               minStart >= 0 &&
               maxEnd <= textData.Text.TextGlyphCount &&
               minStart < maxEnd &&
               subdivisions != null;
    }

    public override OneOf<None, IChangeInfo, List<IChangeInfo>> Apply(Document target, bool firstApply,
        out bool ignoreInUndo)
    {
        ignoreInUndo = false;

        var node = target.FindNodeOrThrow<VectorLayerNode>(memberId);

        if (node.EmbeddedShapeData is not TextVectorData textData)
        {
            throw new InvalidOperationException("Node does not contain TextVectorData.");
        }

        List<IChangeInfo> changes = new List<IChangeInfo>();

        for (var index = subdivisions.Count - 1; index >= 0; index--)
        {
            var subdivision = subdivisions[index];

            if (index == 0)
            {
                if (node.EmbeddedShapeData is TextVectorData textVectorData)
                {
                    textVectorData.Text = subdivision.text;
                    textVectorData.TransformationMatrix =
                        textData.TransformationMatrix.PostConcat(
                            Matrix3X3.CreateTranslation(subdivision.offset.X, subdivision.offset.Y));
                }

                var aabb = textData.TransformedVisualAABB.RoundOutwards();
                var affected = new AffectedArea(OperationHelper.FindChunksTouchingRectangle(
                    (RectI)aabb,
                    ChunkyImage.FullChunkSize));

                changes.Add(new VectorShape_ChangeInfo(node.Id, affected));
                continue;
            }

            if (node.EmbeddedShapeData.Clone() is not TextVectorData data)
            {
                throw new InvalidOperationException("Failed to clone TextVectorData.");
            }

            VectorLayerNode newNode = node.Clone() as VectorLayerNode;

            if (newNode == null)
            {
                throw new InvalidOperationException("Failed to clone VectorLayerNode.");
            }

            RichText text = subdivision.text.Clone();

            if (text.RawText.EndsWith("\n"))
            {
                TextInline? lastInline = text.Inlines.LastOrDefault();

                if (lastInline != null)
                {
                    lastInline.Text = lastInline.Text[..^1];

                    if (lastInline.Text.Length == 0)
                    {
                        text.RemoveInline(lastInline);
                    }
                }
            }

            newNode.Id = newLayerIds[index - 1];

            newNode.DisplayName = text.RawText.Length > 20
                ? text.RawText[..20].ReplaceLineEndings("") + "..."
                : text.RawText.ReplaceLineEndings("");

            data.Text = text;
            data.TransformationMatrix =
                textData.TransformationMatrix.PostConcat(Matrix3X3.CreateTranslation(subdivision.offset.X,
                    subdivision.offset.Y));
            newNode.EmbeddedShapeData = data;

            target.NodeGraph.AddNode(newNode);

            changes.Add(CreateLayer_ChangeInfo.FromLayer(newNode));
            changes.AddRange(NodeOperations.AppendMember(node, newNode, out var positions));

            foreach (var position in positions)
            {
                originalPositions[position.Key] = position.Value;
            }
        }

        return changes;
    }

    public override OneOf<None, IChangeInfo, List<IChangeInfo>> Revert(Document target)
    {
        var node = target.FindNodeOrThrow<VectorLayerNode>(memberId);

        if (node.EmbeddedShapeData is not TextVectorData textData)
        {
            throw new InvalidOperationException("Node does not contain TextVectorData.");
        }

        textData.Text = originalText ?? default;

        List<IChangeInfo> changes = new List<IChangeInfo>();

        AffectedArea affected = new AffectedArea(
            OperationHelper.FindChunksTouchingRectangle(
                (RectI)textData.TransformedVisualAABB.RoundOutwards(),
                ChunkyImage.FullChunkSize));

        changes.Add(new VectorShape_ChangeInfo(node.Id, affected));

        changes.AddRange(NodeOperations.RevertPositions(
            originalPositions,
            target));

        foreach (var newLayerId in newLayerIds)
        {
            var newNode = target.FindNode<VectorLayerNode>(newLayerId);

            if (newNode != null)
            {
                changes.AddRange(NodeOperations.DetachStructureNode(newNode));
                changes.Add(new DeleteStructureMember_ChangeInfo(newLayerId));

                target.NodeGraph.RemoveNode(newNode);
            }
        }

        originalPositions.Clear();

        return changes;
    }

    private List<(RichText text, VecD offset)>? GetSubdivisions(int start, int end,
        RichText text, bool extractEachCharacter)
    {
        if (start == 0 && end == text.TextGlyphCount && !extractEachCharacter)
        {
            return null;
        }

        if (end - start == 1 && start < text.TextGlyphCount && text.GetCharAtCursor(start) == "\n")
        {
            return null;
        }

        var result = new List<(RichText text, VecD offset)>();
        int currentStart = 0;
        originalText.IndexOnLine(selectionStart, out int startLineIndex);
        originalText.IndexOnLine(selectionEnd, out int endLineIndex);
        var lineRanges = new (int lineStart, int lineEnd)[originalText.Lines.Length];
        for (int line = 0; line < lineRanges.Length; line++)
        {
            lineRanges[line] = originalText.GetLineStartEnd(line);
        }

        int cursorPos = 0;
        int offsetPos = 0;
        int currentOffsetPos = 0;
        RichText currentRichText = new RichText();
        var glyphPositions = text.GetGlyphPositions(false);

        foreach (var textInline in text.Inlines)
        {
            var inlineText = GetTextElements(textInline.Text);
            if (inlineText.Length == 0) continue;
            SetupRichTextInline(textInline, currentRichText);
            for (var i = 0; i < inlineText.Length; i++)
            {
                var elem = inlineText[i];
                bool preIncremented = false;
                if (IsBoundary(elem, currentStart, startLineIndex, endLineIndex, cursorPos, extractEachCharacter, i,
                        lineRanges))
                {
                    VecD offset = (VecD)glyphPositions[currentOffsetPos];
                    TrimEmpty(currentRichText);
                    if (!string.IsNullOrEmpty(currentRichText.RawText))
                    {
                        result.Add(new(currentRichText, offset));
                        currentRichText = new RichText();
                        SetupRichTextInline(textInline, currentRichText);

                        if (elem == "\n")
                        {
                            offsetPos++;
                            preIncremented = true;
                        }

                        currentStart = cursorPos;
                        currentOffsetPos = offsetPos;
                    }
                }

                currentRichText.Inlines.LastOrDefault().Text += elem;

                cursorPos++;
                if (!preIncremented)
                    offsetPos++;
            }
        }

        if (currentRichText.Inlines.LastOrDefault()?.Text != "")
        {
            if (currentRichText.RawText != "\n")
            {
                VecD offset = (VecD)glyphPositions[currentOffsetPos];
                TrimEmpty(currentRichText);
                if (!string.IsNullOrEmpty(currentRichText.RawText))
                {
                    result.Add(new(currentRichText, offset));
                }
            }
        }

        return result;
    }

    private void TrimEmpty(RichText currentRichText)
    {
        for (var i = 0; i < currentRichText.Inlines.Count; i++)
        {
            var textInline = currentRichText.Inlines[i];
            if (textInline.Text.Length > 1 || i == 0 || i == currentRichText.Inlines.Count - 1)
                textInline.Text = textInline.Text.Trim('\n');
        }
    }

    // Same lookup as RichText.IndexOnLine, over line ranges computed once per extraction
    private static int FindLineIndex((int lineStart, int lineEnd)[] lineRanges, int cursorPos)
    {
        for (int i = 0; i < lineRanges.Length; i++)
        {
            if (cursorPos >= lineRanges[i].lineStart && cursorPos <= lineRanges[i].lineEnd)
            {
                return i;
            }
        }

        return lineRanges.Length - 1;
    }

    private bool IsBoundary(string elem, int startingPos, int startingIndex, int endingIndex, int cursorPos,
        bool extractEachCharacter, int indexOnInline, (int lineStart, int lineEnd)[] lineRanges)
    {
        int lineIndex = FindLineIndex(lineRanges, cursorPos);
        var startEnd = lineRanges[lineIndex];

        bool wasApproachingSelection = startingPos < selectionStart;
        bool wasWithinSelection = startingPos >= selectionStart && startingPos < selectionEnd;
        bool isWithinSelection = cursorPos >= selectionStart && cursorPos <= selectionEnd;
        bool isPastSelection = cursorPos > selectionEnd;

        bool isNewLine = elem == "\n";
        bool startedInTheMiddleOfTheLine = startingPos > startEnd.lineStart && startingPos < startEnd.lineEnd;
        bool isStartingLine = startingIndex == lineIndex;
        bool isEndingLine = endingIndex == lineIndex;
        bool isFullyCoveredLine = !isStartingLine && !isEndingLine;

        if (wasApproachingSelection)
        {
            return isWithinSelection;
        }

        if (extractEachCharacter && elem != "\n" && isWithinSelection)
        {
            return true;
        }

        if (wasWithinSelection && isWithinSelection)
        {
            if (isNewLine)
            {
                return !isFullyCoveredLine;
            }
            else
            {
                if (indexOnInline == 0 && !isFullyCoveredLine) return true;

                return cursorPos == selectionEnd;
            }
        }

        if (!wasWithinSelection && isPastSelection)
        {
            if (isNewLine)
            {
                return startedInTheMiddleOfTheLine;
            }

            return cursorPos == originalText.TextGlyphCount;
        }

        return isNewLine && !isFullyCoveredLine;
    }

    private static void SetupRichTextInline(TextInline textInline, RichText currentRichText)
    {
        var inline = textInline.Clone();
        inline.Text = "";
        currentRichText.AddInline(inline);
    }

    private int FindNextStop(int globalElementIndex)
    {
        if (globalElementIndex < selectionStart) return selectionStart;
        if (globalElementIndex < selectionEnd) return selectionEnd;

        return originalText.TextGlyphCount;
    }


    private static string[] GetTextElements(string text)
    {
        var elements = new List<string>();

        var enumerator =
            StringInfo.GetTextElementEnumerator(text);

        while (enumerator.MoveNext())
        {
            elements.Add(enumerator.GetTextElement());
        }

        return elements.ToArray();
    }
}
