namespace ThumbcacheViewer;

internal enum ThumbnailFormat
{
    Bmp,
    Jpeg,
    Png
}

internal sealed record ThumbcacheEntry(
    string DatabasePath,
    ulong Hash,
    long Offset,
    long DataOffset,
    int DataSize,
    ThumbnailFormat Format,
    int Width,
    int Height,
    string Identifier)
{
    public string DatabaseName => Path.GetFileName(DatabasePath);
    public string Extension => Format switch
    {
        ThumbnailFormat.Bmp => "bmp",
        ThumbnailFormat.Jpeg => "jpg",
        _ => "png"
    };
    public string FormatName => Format switch
    {
        ThumbnailFormat.Bmp => "BMP",
        ThumbnailFormat.Jpeg => "JPEG",
        _ => "PNG"
    };
}
