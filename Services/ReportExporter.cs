using System.Net;
using System.Text;
using DiskLoom.Models;

namespace DiskLoom.Services;

public static class ReportExporter
{
    public static void ExportCsv(FileSystemNode root, string filePath)
    {
        var sb = new StringBuilder();
        sb.AppendLine(L.Get(
            "Yol;Ad;Tür;Boyut (Bayt);Boyut;Ayrılan (Bayt);Yüzde (%);Dosya Sayısı;Klasör Sayısı;Son Değişiklik",
            "Path;Name;Type;Size (Bytes);Size;Allocated (Bytes);Percent (%);Files;Folders;Last Modified"));

        long cs = FileSystemNode.ActiveClusterSize;
        string folderLabel = L.Get("Klasör", "Folder");
        string fileLabel = L.Get("Dosya", "File");

        void WriteNode(FileSystemNode node)
        {
            string type = node.IsDirectory ? folderLabel : fileLabel;
            string pct = node.PercentOfRoot(root.Size).ToString("F2");
            string mod = node.LastModified == DateTime.MinValue ? "" : node.LastModified.ToString("yyyy-MM-dd HH:mm:ss");

            sb.Append(EscapeCsv(node.FullPath)).Append(';')
              .Append(EscapeCsv(node.Name)).Append(';')
              .Append(type).Append(';')
              .Append(node.Size).Append(';')
              .Append(EscapeCsv(SizeFormatter.FormatAuto(node.Size))).Append(';')
              .Append(node.AllocatedSize).Append(';')
              .Append(pct).Append(';')
              .Append(node.FileCount).Append(';')
              .Append(node.FolderCount).Append(';')
              .Append(mod).AppendLine();

            if (!node.IsDirectory) return;

            var subDirs = node.SubDirs;
            for (int i = 0; i < subDirs.Count; i++)
            {
                WriteNode(subDirs[i]);
            }

            var files = node.Files;
            if (files.Length > 0)
            {
                string dirPath = node.FullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                for (int i = 0; i < files.Length; i++)
                {
                    ref readonly var f = ref files[i];
                    long alloc = f.GetAllocatedSize(cs);
                    double fPct = root.Size > 0 ? Math.Clamp((double)f.Size / root.Size * 100.0, 0.0, 100.0) : 0.0;
                    string fMod = f.LastModified == DateTime.MinValue ? "" : f.LastModified.ToString("yyyy-MM-dd HH:mm:ss");

                    sb.Append(EscapeCsv(dirPath + Path.DirectorySeparatorChar + f.Name)).Append(';')
                      .Append(EscapeCsv(f.Name)).Append(';')
                      .Append(fileLabel).Append(';')
                      .Append(f.Size).Append(';')
                      .Append(EscapeCsv(SizeFormatter.FormatAuto(f.Size))).Append(';')
                      .Append(alloc).Append(';')
                      .Append(fPct.ToString("F2")).Append(';')
                      .Append("1;0;")
                      .Append(fMod).AppendLine();
                }
            }
        }

        WriteNode(root);
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public static void ExportHtml(FileSystemNode root, string filePath)
    {
        var sb = new StringBuilder();
        string htmlLang = L.IsEnglish ? "en" : "tr";
        string title = L.Get("DiskLoom — Disk Kullanım Raporu", "DiskLoom — Disk Usage Report");
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine($"<html lang=\"{htmlLang}\"><head><meta charset=\"UTF-8\"><title>{title}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:'Segoe UI',sans-serif;background:#f5f7fa;color:#222;margin:24px;}");
        sb.AppendLine("h1{font-size:20px;margin-bottom:6px;} .meta{color:#666;margin-bottom:18px;font-size:13px;}");
        sb.AppendLine("table{border-collapse:collapse;width:100%;background:#fff;box-shadow:0 1px 4px rgba(0,0,0,.08);}");
        sb.AppendLine("th,td{padding:7px 10px;border-bottom:1px solid #e6e9ef;text-align:left;font-size:13px;}");
        sb.AppendLine("th{background:#2b579a;color:#fff;} tr:hover{background:#f0f5ff;}");
        sb.AppendLine(".num{text-align:right;white-space:nowrap;}");
        sb.AppendLine(".bar-wrap{width:120px;height:12px;background:#e9edf5;border-radius:3px;overflow:hidden;display:inline-block;vertical-align:middle;margin-right:6px;}");
        sb.AppendLine(".bar{height:100%;background:linear-gradient(90deg,#4a90e2,#2b579a);}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine($"<h1>{L.Get("Disk Kullanım Raporu", "Disk Usage Report")}: {WebUtility.HtmlEncode(root.FullPath)}</h1>");
        sb.AppendLine(L.Get(
            $"<div class=\"meta\">Toplam Boyut: <b>{SizeFormatter.FormatAuto(root.Size)}</b> | Dosya: <b>{root.FileCount:N0}</b> | Klasör: <b>{root.FolderCount:N0}</b> | Tarih: {DateTime.Now:dd.MM.yyyy HH:mm}</div>",
            $"<div class=\"meta\">Total Size: <b>{SizeFormatter.FormatAuto(root.Size)}</b> | Files: <b>{root.FileCount:N0}</b> | Folders: <b>{root.FolderCount:N0}</b> | Date: {DateTime.Now:yyyy-MM-dd HH:mm}</div>"));
        sb.AppendLine(L.Get(
            "<table><thead><tr><th>Ad</th><th class=\"num\">Boyut</th><th class=\"num\">Ayrılan</th><th>Yüzde</th><th class=\"num\">Dosya</th><th class=\"num\">Klasör</th><th>Son Değişiklik</th></tr></thead><tbody>",
            "<table><thead><tr><th>Name</th><th class=\"num\">Size</th><th class=\"num\">Allocated</th><th>Percent</th><th class=\"num\">Files</th><th class=\"num\">Folders</th><th>Last Modified</th></tr></thead><tbody>"));

        void WriteRows(FileSystemNode node, int depth)
        {
            if (depth > 3) return; // Keep HTML report readable and fast
            double pct = node.PercentOfRoot(root.Size);
            string indent = new string('\u00A0', depth * 4);
            string icon = node.IsDirectory ? "&#128193; " : "&#128196; ";
            string mod = node.LastModified == DateTime.MinValue ? "-" : node.LastModified.ToString("dd.MM.yyyy HH:mm");

            sb.AppendLine($"<tr><td>{indent}{icon}{WebUtility.HtmlEncode(node.Name)}</td>" +
                          $"<td class=\"num\">{SizeFormatter.FormatAuto(node.Size)}</td>" +
                          $"<td class=\"num\">{SizeFormatter.FormatAuto(node.AllocatedSize)}</td>" +
                          $"<td><div class=\"bar-wrap\"><div class=\"bar\" style=\"width:{pct.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}%\"></div></div>{pct:F1}%</td>" +
                          $"<td class=\"num\">{node.FileCount:N0}</td>" +
                          $"<td class=\"num\">{node.FolderCount:N0}</td>" +
                          $"<td>{mod}</td></tr>");

            if (node.IsDirectory)
            {
                foreach (var child in node.GetChildren(SortColumn.Size, false).Take(50))
                {
                    WriteRows(child, depth + 1);
                }
            }
        }

        WriteRows(root, 0);
        sb.AppendLine("</tbody></table></body></html>");
        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains(';') || value.Contains('"') || value.Contains('\n'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return value;
    }
}
