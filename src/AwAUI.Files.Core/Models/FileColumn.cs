namespace AwAUI.Files.Core.Models;

public enum FileSortColumn
{
    Name,
    Modified,
    Created,
    Type,
    Extension,
    Size,
}

/// <summary>
/// 列描述：表头与行模板共用同一份定义，避免两处手写列名与取值口径。
/// </summary>
public sealed class FileColumn
{
    public string Header { get; }
    public string HeaderClass { get; }
    public string RowClass { get; }
    public FileSortColumn Sort { get; }

    public FileColumn(string header, string headerClass, string rowClass, FileSortColumn sort)
    {
        Header = header;
        HeaderClass = headerClass;
        RowClass = rowClass;
        Sort = sort;
    }

    public string ValueOf(FileEntry entry) => Sort switch
    {
        FileSortColumn.Modified => entry.ModifiedText,
        FileSortColumn.Created => entry.CreationTime == default ? "—" : entry.CreationTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
        FileSortColumn.Type => entry.TypeText,
        FileSortColumn.Extension => entry.Extension,
        FileSortColumn.Size => entry.SizeText,
        _ => entry.Name,
    };
}

public static class FileColumns
{
    public static readonly FileColumn[] All =
    [
        new FileColumn("名称", "col-name", "file-name", FileSortColumn.Name),
        new FileColumn("修改日期", "col-date", "file-date", FileSortColumn.Modified),
        new FileColumn("类型", "col-type", "file-type", FileSortColumn.Type),
        new FileColumn("大小", "col-size", "file-size", FileSortColumn.Size),
        new FileColumn("创建日期", "col-created", "file-created", FileSortColumn.Created),
        new FileColumn("扩展名", "col-ext", "file-ext", FileSortColumn.Extension),
    ];
}
