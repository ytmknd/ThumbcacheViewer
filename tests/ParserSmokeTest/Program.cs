using ThumbcacheViewer;

string folder = args.Length > 0 ? args[0] : Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "Microsoft", "Windows", "Explorer");
if (!Directory.Exists(folder))
{
    Console.Error.WriteLine($"フォルダがありません: {folder}");
    return 1;
}

int total = 0;
int failed = 0;
foreach (string path in ThumbcacheFiles.GetFiles(folder).Order())
{
    try
    {
        var entries = ThumbcacheParser.Parse(path);
        Console.WriteLine($"{Path.GetFileName(path)}: {entries.Count} 件");
        total += entries.Count;
        if (entries.Count > 0)
        {
            byte[] firstImage = ThumbcacheParser.ReadImage(entries[0]);
            if (firstImage.Length != entries[0].DataSize)
                throw new InvalidDataException("読み出しサイズが一致しません。");
        }
    }
    catch (InvalidDataException ex)
    {
        Console.WriteLine($"{Path.GetFileName(path)}: スキップ ({ex.Message})");
    }
    catch (IOException ex)
    {
        failed++;
        Console.Error.WriteLine($"{Path.GetFileName(path)}: {ex.Message}");
    }
}
Console.WriteLine($"合計: {total} 件 / 読み取り失敗: {failed} 件");
return failed == 0 ? 0 : 1;
