namespace DynamicIsland;

// Pick the caption on entry to the timed cue. As in upstream, a title chosen for a long
// instrumental gap stays until the next cue; the four-second threshold is not a countdown.
internal sealed class CompactCaptionCue
{
    const double TitleGapSeconds = 4;
    LyricsService.Line[]? _source;
    int _cueIndex;
    bool _showsTitle;

    internal bool ShowsTitle(LyricsService.Line[] source, int index, double remainingSeconds)
    {
        if (ReferenceEquals(_source, source) && index == _cueIndex) return _showsTitle;
        _source = source;
        _cueIndex = index;
        return _showsTitle = index < 0 || source[index].Text.Length == 0 && remainingSeconds >= TitleGapSeconds;
    }
}
