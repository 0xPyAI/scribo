using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;

namespace Scribo;

internal static class GuideFile
{
    private static readonly SearchValues<char> Base64 = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=");

    private const string Styles = """
        *{box-sizing:border-box}
        body{background:#f5f7fa;color:#10182c;font:17px/1.55 "Segoe UI",sans-serif;margin:0}
        main{width:min(100% - 32px,980px);margin:auto;padding:44px 0}
        header{padding:8px 6px 20px}
        .brand, .count{font-size:.78rem;font-weight:700;letter-spacing:.12em;text-transform:uppercase}
        .brand{display:inline-block;background:#ffe600;border:2px solid #10182c;padding:6px 14px;border-radius:12px}
        .count{margin-left:16px;color:#4945b5}
        h1{font-size:clamp(1.85rem,6vw,3rem);line-height:1.18;margin:22px 0 10px;letter-spacing:-.035em}
        h1,p{overflow-wrap:anywhere}
        ol{list-style:none;margin:0;padding:0}
        li{background:white;border:1px solid #d4dbe7;box-shadow:0 3px 0 #dfe5ee;border-radius:18px;
           margin:0 0 24px;padding:clamp(12px,3vw,24px);break-inside:avoid}
        p{display:flex;align-items:baseline;gap:14px;margin:0 0 19px;font-weight:600;font-size:1.1rem;white-space:pre-wrap}
        .number,.pin{display:grid;place-items:center;flex:none;border:2px solid #0f172a;background:#ffe600;color:#0f172a;
                     width:34px;height:34px;border-radius:50%;font-size:16px;font-weight:bold;line-height:1}
        figure{position:relative;margin:0;border-radius:10px;border:1px solid #dce1eb}
        img{display:block;width:100%;height:auto;border-radius:10px}
        .pin{position:absolute;transform:translate(-50%,-50%);box-shadow:0 0 0 3px white,0 0 0 6px #4f46e5cc;
             width:clamp(22px,4vw,32px);height:clamp(22px,4vw,32px);font-size:14px;pointer-events:none}
        figure:hover .pin,figure:focus .pin{opacity:.22}
        footer{text-align:center;color:#64748b;font-size:.85rem}
        @media(max-width:520px){body{font-size:15px}main{padding-top:18px}p{font-size:1rem}}
        """;

    internal static void Write(string path, string title, IReadOnlyList<GuideStep> steps)
    {
        if (!path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a file with the .html extension.");
        if (steps.Count is < 1 or > GuideSession.MaxSteps || string.IsNullOrWhiteSpace(title))
            throw new InvalidDataException("Give the guide a title and include at least one step.");
        string heading = HtmlEncoder.Default.Encode(title.Trim());
        AtomicFile.Write(path, stream =>
        {
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 16_384, leaveOpen: true);
            writer.WriteLine($"""
                <!doctype html>
                <html lang="en"><head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width,initial-scale=1">
                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
                <title>{heading}</title><style>{Styles}</style>
                </head><body><main>
                <header><span class="brand">Scribo</span><span class="count">{steps.Count} {(steps.Count == 1 ? "step" : "steps")}</span>
                <h1>{heading}</h1></header>
                <ol>
                """);
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (step.X is not (>= 0 and <= 1) || step.Y is not (>= 0 and <= 1) ||
                    !step.Image.StartsWith("iVBORw0KGgo", StringComparison.Ordinal) ||
                    step.Image.AsSpan().ContainsAnyExcept(Base64))
                    throw new InvalidDataException($"Step {i + 1} has an invalid image or marker.");
                int n = i + 1;
                string caption = HtmlEncoder.Default.Encode(string.IsNullOrWhiteSpace(step.Caption)
                    ? $"{step.Action} the highlighted point." : step.Caption.Trim());
                string position = FormattableString.Invariant($"left:{step.X * 100:F3}%;top:{step.Y * 100:F3}%");
                writer.WriteLine($"<li><p><span class=\"number\">{n}</span>{caption}</p>");
                writer.Write($"<figure tabindex=\"0\"><img alt=\"Step {n}\" src=\"data:image/png;base64,");
                writer.Write(step.Image);
                writer.WriteLine($"\"/><span class=\"pin\" aria-hidden=\"true\" style=\"{position}\">{n}</span></figure></li>");
            }
            writer.WriteLine("</ol><footer>Created with Scribo</footer></main></body></html>");
        });
    }
}
