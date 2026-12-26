using System.Collections.Generic;
using Godot;

/// <summary>
/// Small line icons for buttons and signs, drawn white so that the place where they stand can tint them. They are from Lucide
/// (https://lucide.dev, ISC licence, see ui/Lucide-LICENSE.txt) and kept as text, so nothing has to be imported.
/// </summary>
public static class UiIcons
{
    private static readonly Dictionary<string, Texture2D> Made = new();

    /// <summary>An icon by its Lucide name, 24 units wide and sharp up to three times that. An unknown name is an error.</summary>
    public static Texture2D Get(string name)
    {
        if (Made.TryGetValue(name, out var known)) return known;
        using var image = new Image();
        string svg = "<svg xmlns='http://www.w3.org/2000/svg' width='24' height='24' viewBox='0 0 24 24' fill='none' stroke='#ffffff' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'>" + Shapes[name] + "</svg>";
        image.LoadSvgFromString(svg, 3);
        image.GenerateMipmaps();
        return Made[name] = ImageTexture.CreateFromImage(image);
    }

    private static readonly Dictionary<string, string> Shapes = new()
    {
        ["axe"] = "<path d='m14 12-8.381 8.38a1 1 0 0 1-3.001-3L11 9' /> <path d='M15 15.5a.5.5 0 0 0 .5.5A6.5 6.5 0 0 0 22 9.5a.5.5 0 0 0-.5-.5h-1.672a2 2 0 0 1-1.414-.586l-5.062-5.062a1.205 1.205 0 0 0-1.704 0L9.352 5.648a1.205 1.205 0 0 0 0 1.704l5.062 5.062A2 2 0 0 1 15 13.828z' />",
        ["book-open"] = "<path d='M12 5v16' /> <path d='M20.001 19A2 2 0 0 0 22 17V5a2 2 0 0 0-1.999-2L16 3.002A5 5 0 0 0 12 5a5 5 0 0 0-4-2H4a2 2 0 0 0-2 2v12a2 2 0 0 0 1.999 2H8a5 5 0 0 1 4 2 5 5 0 0 1 4-2z' />",
        ["chevron-right"] = "<path d='m9 18 6-6-6-6' />",
        ["chevron-down"] = "<path d='m6 9 6 6 6-6' />",
        ["chevrons-right"] = "<path d='m6 17 5-5-5-5' /> <path d='m13 17 5-5-5-5' />",
        ["circle-question-mark"] = "<circle cx='12' cy='12' r='10' /> <path d='M9 9.5a3 2.5 0 0 1 6 0c0 2-2 2-3 3.5' /> <path d='M12 17h.01' />",
        ["coins"] = "<path d='M13.744 17.736a6 6 0 1 1-7.48-7.48' /> <path d='M15 6h1v4' /> <path d='m6.134 14.768.866-.5 2 3.464' /> <circle cx='16' cy='8' r='6' />",
        ["crosshair"] = "<circle cx='12' cy='12' r='10' /> <line x1='22' x2='18' y1='12' y2='12' /> <line x1='6' x2='2' y1='12' y2='12' /> <line x1='12' x2='12' y1='6' y2='2' /> <line x1='12' x2='12' y1='22' y2='18' />",
        ["door-open"] = "<path d='M10 21H2' /> <path d='M10 3H7a2 2 0 0 0-2 2v16' /> <path d='M14 12h.01' /> <path d='M19 21V5a2 2 0 0 0-1.675-1.974l-6.163-1.013A1 1 0 0 0 10 3v18a1 1 0 0 0 1.124.992z' /> <path d='M22 21h-3' />",
        ["droplets"] = "<path d='M7 16.3c2.2 0 4-1.83 4-4.05 0-1.16-.57-2.26-1.71-3.19S7.29 6.75 7 5.3c-.29 1.45-1.14 2.84-2.29 3.76S3 11.1 3 12.25c0 2.22 1.8 4.05 4 4.05' /> <path d='M12.56 6.6A11 11 0 0 0 14 3.02c.5 2.5 2 4.9 4 6.5s3 3.5 3 5.5a6.98 6.98 0 0 1-11.91 4.97' />",
        ["eye"] = "<path d='M2.062 12.348a1 1 0 0 1 0-.696 10.75 10.75 0 0 1 19.876 0 1 1 0 0 1 0 .696 10.75 10.75 0 0 1-19.876 0' /> <circle cx='12' cy='12' r='3' />",
        ["fast-forward"] = "<path d='M12 6a2 2 0 0 1 3.414-1.414l6 6a2 2 0 0 1 0 2.828l-6 6A2 2 0 0 1 12 18z' /> <path d='M2 6a2 2 0 0 1 3.414-1.414l6 6a2 2 0 0 1 0 2.828l-6 6A2 2 0 0 1 2 18z' />",
        ["flame"] = "<path d='M12 3q1 4 4 6.5t3 5.5a1 1 0 0 1-14 0 5 5 0 0 1 1-3 1 1 0 0 0 5 0c0-2-1.5-3-1.5-5q0-2 2.5-4' />",
        ["folder-open"] = "<path d='m6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2' />",
        ["footprints"] = "<path d='M4 16v-2.38C4 11.5 2.97 10.5 3 8c.03-2.72 1.49-6 4.5-6C9.37 2 10 3.8 10 5.5c0 3.11-2 5.66-2 8.68V16a2 2 0 1 1-4 0' /> <path d='M20 20v-2.38c0-2.12 1.03-3.12 1-5.62-.03-2.72-1.49-6-4.5-6C14.63 6 14 7.8 14 9.5c0 3.11 2 5.66 2 8.68V20a2 2 0 1 0 4 0' /> <path d='M16 17h4' /> <path d='M4 13h4' />",
        ["hammer"] = "<path d='m15 12-9.373 9.373a1 1 0 0 1-3.001-3L12 9' /> <path d='m18 15 4-4' /> <path d='m21.5 11.5-1.914-1.914A2 2 0 0 1 19 8.172v-.344a2 2 0 0 0-.586-1.414l-1.657-1.657A6 6 0 0 0 12.516 3H9l1.243 1.243A6 6 0 0 1 12 8.485V10l2 2h1.172a2 2 0 0 1 1.414.586L18.5 14.5' />",
        ["hand"] = "<path d='M18 11V6a2 2 0 0 0-2-2 2 2 0 0 0-2 2' /> <path d='M14 10V4a2 2 0 0 0-2-2 2 2 0 0 0-2 2v2' /> <path d='M10 10.5V6a2 2 0 0 0-2-2 2 2 0 0 0-2 2v8' /> <path d='M18 8a2 2 0 1 1 4 0v6a8 8 0 0 1-8 8h-2c-2.8 0-4.5-.86-5.99-2.34l-3.6-3.6a2 2 0 0 1 2.83-2.82L7 15' />",
        ["hourglass"] = "<path d='M5 22h14' /> <path d='M5 2h14' /> <path d='M17 22v-4.172a2 2 0 0 0-.586-1.414L12 12l-4.414 4.414A2 2 0 0 0 7 17.828V22' /> <path d='M7 2v4.172a2 2 0 0 0 .586 1.414L12 12l4.414-4.414A2 2 0 0 0 17 6.172V2' />",
        ["target"] = "<circle cx='12' cy='12' r='10' /> <circle cx='12' cy='12' r='6' /> <circle cx='12' cy='12' r='2' />",
        ["shovel"] = "<path d='M21.56 4.56a1.5 1.5 0 0 1 0 2.122l-.47.47a3 3 0 0 1-4.212-.03 3 3 0 0 1 0-4.243l.44-.44a1.5 1.5 0 0 1 2.121 0z' /> <path d='M3 22a1 1 0 0 1-1-1v-3.586a1 1 0 0 1 .293-.707l3.355-3.355a1.205 1.205 0 0 1 1.704 0l3.296 3.296a1.205 1.205 0 0 1 0 1.704l-3.355 3.355a1 1 0 0 1-.707.293z' /> <path d='m9 15 7.879-7.878' />",
        ["moon"] = "<path d='M20.985 12.486a9 9 0 1 1-9.473-9.472c.405-.022.617.46.402.803a6 6 0 0 0 8.268 8.268c.344-.215.825-.004.803.401' />",
        ["bus"] = "<path d='M8 6v6' /> <path d='M15 6v6' /> <path d='M2 12h19.6' /> <path d='M18 18h3s.5-1.7.8-2.8c.1-.4.2-.8.2-1.2s-.1-.8-.2-1.2l-1.4-5C20.1 6.8 19.1 6 18 6H4a2 2 0 0 0-2 2v10h3' /> <circle cx='7' cy='18' r='2' /> <path d='M9 18h5' /> <circle cx='16' cy='18' r='2' />",
        ["house"] = "<path d='M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8' /> <path d='M3 10a2 2 0 0 1 .709-1.528l7-6a2 2 0 0 1 2.582 0l7 6A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z' />",
        ["lamp"] = "<path d='M12 12v6' /> <path d='M4.077 10.615A1 1 0 0 0 5 12h14a1 1 0 0 0 .923-1.385l-3.077-7.384A2 2 0 0 0 15 2H9a2 2 0 0 0-1.846 1.23Z' /> <path d='M8 20a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v1a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1z' />",
        ["layers"] = "<path d='M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83z' /> <path d='M2 12a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 12' /> <path d='M2 17a1 1 0 0 0 .58.91l8.6 3.91a2 2 0 0 0 1.65 0l8.58-3.9A1 1 0 0 0 22 17' />",
        ["list-checks"] = "<path d='M13 5h8' /> <path d='M13 12h8' /> <path d='M13 19h8' /> <path d='m3 17 2 2 4-4' /> <path d='m3 7 2 2 4-4' />",
        ["lock"] = "<rect width='18' height='11' x='3' y='11' rx='2' ry='2' /> <path d='M7 11V7a5 5 0 0 1 10 0v4' />",
        ["log-out"] = "<path d='m16 17 5-5-5-5' /> <path d='M21 12H9' /> <path d='M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4' />",
        ["maximize"] = "<path d='M8 3H5a2 2 0 0 0-2 2v3' /> <path d='M21 8V5a2 2 0 0 0-2-2h-3' /> <path d='M3 16v3a2 2 0 0 0 2 2h3' /> <path d='M16 21h3a2 2 0 0 0 2-2v-3' />",
        ["menu"] = "<path d='M4 5h16' /> <path d='M4 12h16' /> <path d='M4 19h16' />",
        ["pause"] = "<rect x='14' y='3' width='5' height='18' rx='1' /> <rect x='5' y='3' width='5' height='18' rx='1' />",
        ["play"] = "<path d='M5 5a2 2 0 0 1 3.008-1.728l11.997 6.998a2 2 0 0 1 .003 3.458l-12 7A2 2 0 0 1 5 19z' />",
        ["rotate-ccw"] = "<path d='M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8' /> <path d='M3 3v5h5' />",
        ["save"] = "<path d='M15.2 3a2 2 0 0 1 1.4.6l3.8 3.8a2 2 0 0 1 .6 1.4V19a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z' /> <path d='M17 21v-7a1 1 0 0 0-1-1H8a1 1 0 0 0-1 1v7' /> <path d='M7 3v4a1 1 0 0 0 1 1h7' />",
        ["search"] = "<path d='m21 21-4.34-4.34' /> <circle cx='11' cy='11' r='8' />",
        ["settings"] = "<path d='M9.671 4.136a2.34 2.34 0 0 1 4.659 0 2.34 2.34 0 0 0 3.319 1.915 2.34 2.34 0 0 1 2.33 4.033 2.34 2.34 0 0 0 0 3.831 2.34 2.34 0 0 1-2.33 4.033 2.34 2.34 0 0 0-3.319 1.915 2.34 2.34 0 0 1-4.659 0 2.34 2.34 0 0 0-3.32-1.915 2.34 2.34 0 0 1-2.33-4.033 2.34 2.34 0 0 0 0-3.831A2.34 2.34 0 0 1 6.35 6.051a2.34 2.34 0 0 0 3.319-1.915' /> <circle cx='12' cy='12' r='3' />",
        ["skip-forward"] = "<path d='M21 4v16' /> <path d='M6.029 4.285A2 2 0 0 0 3 6v12a2 2 0 0 0 3.029 1.715l9.997-5.998a2 2 0 0 0 .003-3.432z' />",
        ["snowflake"] = "<path d='m10 20-1.25-2.5L6 18' /> <path d='M10 4 8.75 6.5 6 6' /> <path d='m14 20 1.25-2.5L18 18' /> <path d='m14 4 1.25 2.5L18 6' /> <path d='m17 21-3-6h-4' /> <path d='m17 3-3 6 1.5 3' /> <path d='M2 12h6.5L10 9' /> <path d='m20 10-1.5 2 1.5 2' /> <path d='M22 12h-6.5L14 15' /> <path d='m4 10 1.5 2L4 14' /> <path d='m7 21 3-6-1.5-3' /> <path d='m7 3 3 6h4' />",
        ["sparkles"] = "<path d='M11.017 2.814a1 1 0 0 1 1.966 0l1.051 5.558a2 2 0 0 0 1.594 1.594l5.558 1.051a1 1 0 0 1 0 1.966l-5.558 1.051a2 2 0 0 0-1.594 1.594l-1.051 5.558a1 1 0 0 1-1.966 0l-1.051-5.558a2 2 0 0 0-1.594-1.594l-5.558-1.051a1 1 0 0 1 0-1.966l5.558-1.051a2 2 0 0 0 1.594-1.594z' /> <path d='M20 2v4' /> <path d='M22 4h-4' /> <circle cx='4' cy='20' r='2' />",
        ["trash"] = "<path d='M10 11v6' /> <path d='M14 11v6' /> <path d='M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6' /> <path d='M3 6h18' /> <path d='M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2' />",
        ["type"] = "<path d='M12 4v16' /> <path d='M4 7V5a1 1 0 0 1 1-1h14a1 1 0 0 1 1 1v2' /> <path d='M9 20h6' />",
        ["undo-2"] = "<path d='M9 14 4 9l5-5' /> <path d='M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5 5.5 5.5 0 0 1-5.5 5.5H11' />",
        ["users"] = "<path d='M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2' /> <path d='M16 3.128a4 4 0 0 1 0 7.744' /> <path d='M22 21v-2a4 4 0 0 0-3-3.87' /> <circle cx='9' cy='7' r='4' />",
        ["volume-2"] = "<path d='M11 4.702a.705.705 0 0 0-1.203-.498L6.413 7.587A1.4 1.4 0 0 1 5.416 8H3a1 1 0 0 0-1 1v6a1 1 0 0 0 1 1h2.416a1.4 1.4 0 0 1 .997.413l3.383 3.384A.705.705 0 0 0 11 19.298z' /> <path d='M16 9a5 5 0 0 1 0 6' /> <path d='M19.364 18.364a9 9 0 0 0 0-12.728' />",
        ["wind"] = "<path d='M12.8 19.6A2 2 0 1 0 14 16H2' /> <path d='M17.5 8a2.5 2.5 0 1 1 2 4H2' /> <path d='M9.8 4.4A2 2 0 1 1 11 8H2' />",
        ["wrench"] = "<path d='M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.106-3.105c.32-.322.863-.22.983.218a6 6 0 0 1-8.259 7.057l-7.91 7.91a1 1 0 0 1-2.999-3l7.91-7.91a6 6 0 0 1 7.057-8.259c.438.12.54.662.219.984z' />",
        ["zap"] = "<path d='M15.914 4a1.5 1.5 0 0 0-2.474-1.561l-9 9A1.5 1.5 0 0 0 5.5 14h4.002a.5.5 0 0 1 .471.666L8.086 20a1.5 1.5 0 0 0 2.475 1.56l9-9A1.5 1.5 0 0 0 18.5 10h-3.997a.5.5 0 0 1-.472-.667z' />",
        ["gauge"] = "<path d='m12 14 4-4' /> <path d='M3.34 19a10 10 0 1 1 17.32 0' />",
        ["package"] = "<path d='M11 21.73a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73z' /> <path d='M12 22V12' /> <polyline points='3.29 7 12 12 20.71 7' /> <path d='m7.5 4.27 9 5.15' />",
        ["arrow-up"] = "<path d='m5 12 7-7 7 7' /> <path d='M12 19V5' />",
        ["arrow-down"] = "<path d='M12 5v14' /> <path d='m19 12-7 7-7-7' />",
        // Not from Lucide, but drawn to go with it.
        ["wheel"] = "<circle cx='12' cy='12' r='8' /> <path d='M12 2v7.5' /> <path d='m19 5-5.23 5.23' /> <path d='M22 12h-7.5' /> <path d='m19 19-5.23-5.23' /> <path d='M12 14.5V22' /> <path d='M10.23 13.77 5 19' /> <path d='M9.5 12H2' /> <path d='M10.23 10.23 5 5' /> <circle cx='12' cy='12' r='2.5' />",
        ["pipe"] = "<path d='M2 5h3v8H2' /> <path d='M5 6h9a5 5 0 0 1 5 5v8' /> <path d='M5 12h6a2 2 0 0 1 2 2v5' /> <path d='M11 22v-3h10v3' />",
    };
}
