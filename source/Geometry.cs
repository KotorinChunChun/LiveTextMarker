namespace LiveTextMarker;
public readonly record struct Box(double X, double Y, double Width, double Height)
{
 public double Right => X + Width;
 public double Bottom => Y + Height;
 public bool Valid => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height) && Width >= 2 && Height >= 3 && Width < 20000 && Height < 1000;
 public bool Contains(double x, double y, double tolerance = 2) => Valid && x >= X-tolerance && x <= Right+tolerance && y >= Y-tolerance && y <= Bottom+tolerance;
 public bool Encloses(Box box, double tolerance = 0) => box.Valid &&
  box.X >= X - tolerance && box.Right <= Right + tolerance && box.Y >= Y - tolerance && box.Bottom <= Bottom + tolerance;
 public Box Intersect(Box b) => new(Math.Max(X,b.X), Math.Max(Y,b.Y), Math.Min(Right,b.Right)-Math.Max(X,b.X), Math.Min(Bottom,b.Bottom)-Math.Max(Y,b.Y));
}
public static class Geometry
{
 public static bool NearText(Box box,double x,double y)=>box.Contains(x,y,Math.Clamp(box.Height*0.25,3,6));
 public static Box? Pick(IEnumerable<Box> boxes, double x, double y) => boxes.Where(b=>NearText(b,x,y)).OrderBy(b=>b.Contains(x,y,0)?0:1).ThenBy(b=>Math.Abs((b.Y+b.Height/2)-y)).ThenBy(b=>b.Width).Cast<Box?>().FirstOrDefault();
 public static Box[] MergeRows(IEnumerable<Box> boxes)
 {
  var rows=new List<Box>();
  foreach(var box in boxes.Where(b=>b.Valid).OrderBy(b=>b.Y).ThenBy(b=>b.X)) {
   var index=rows.FindIndex(row=>Math.Abs(row.Y+row.Height/2-box.Y-box.Height/2)<=Math.Min(row.Height,box.Height)*0.4 && box.X<=row.Right+Math.Max(24,Math.Max(row.Height,box.Height)*2) && box.Right>=row.X-24);
   if(index<0) rows.Add(box);
   else { var row=rows[index]; rows[index]=new Box(Math.Min(row.X,box.X),Math.Min(row.Y,box.Y),Math.Max(row.Right,box.Right)-Math.Min(row.X,box.X),Math.Max(row.Bottom,box.Bottom)-Math.Min(row.Y,box.Y)); }
  }
  return rows.OrderBy(b=>b.Y).ThenBy(b=>b.X).ToArray();
 }
 public static Box Underline(Box text, Box screen, double scale, int thickness, double offset) {
  var height=Math.Max(1,Math.Round(thickness*scale,MidpointRounding.AwayFromZero));
  var top=Math.Ceiling(screen.Y); var bottom=Math.Floor(screen.Bottom);
  if(bottom-top<height) return default;
  var y=Math.Clamp(Math.Round(text.Bottom+offset*scale,MidpointRounding.AwayFromZero),top,bottom-height);
  return new Box(text.X,y,text.Width,height).Intersect(screen);
 }
 public static Box Mark(Box text, Box screen, bool highlight, double scale, int thickness, double offset) => highlight ? Highlight(text,screen) : Underline(text,screen,scale,thickness,offset);
 public static Box Highlight(Box text,Box screen)=>text.Intersect(screen);
 public static byte HighlightAlpha(int percent)=>(byte)Math.Round(Math.Clamp(percent,8,30)*255/100.0,MidpointRounding.AwayFromZero);
 public static Box[] ClipRows(IEnumerable<Box> rows,Box scope)=>rows.Select(b=>b.Intersect(scope)).Where(b=>b.Valid).ToArray();
 public static string MarkedText(IEnumerable<DetectedText> parts, Box visible, IReadOnlyList<Box> markedRows, Box layout)
 {
  var rows = parts.Where(part => part.Fits(visible, markedRows))
   .Select(part => (Text: part.Text.Trim(), Box: EnclosingBox(part.Bounds)))
   .Where(row => row.Text.Length > 0).OrderBy(row => row.Box.Y).ThenBy(row => row.Box.X).ToArray();
  if (rows.Length == 0) return "";

  // UIAの枠が本文より広い場合は、幅のある複数行が共有する右端を使う。
  var heights = rows.Select(row => row.Box.Height).Order().ToArray();
  var height = heights[heights.Length / 2];
  var rightmost = rows.Max(row => row.Box.Right);
  var wrapEdge = layout.Right - height * 2;
  if (rows.Count(row => row.Box.Width >= height * 8 && rightmost - row.Box.Right <= height * 1.5) >= 2)
   wrapEdge = Math.Min(wrapEdge, rightmost - height * 1.5);
  var output = new System.Text.StringBuilder(rows[0].Text);
  for (int i = 1; i < rows.Length; i++)
  {
   var previous = rows[i - 1];
   var next = rows[i];
   var gap = next.Box.Y - previous.Box.Bottom;
   var wraps = previous.Box.Right >= wrapEdge && previous.Box.Width >= height * 4
    && Math.Abs(next.Box.X - previous.Box.X) <= height * 1.5
    && gap >= -height * 0.25 && gap <= height * 1.05
    && !previous.Text.Contains('\n') && !next.Text.Contains('\n');
   if (!wraps) output.AppendLine();
   else if ((char.IsAsciiLetterOrDigit(previous.Text[^1]) || ",.;:!?".Contains(previous.Text[^1]))
     && char.IsAsciiLetterOrDigit(next.Text[0])) output.Append(' ');
   output.Append(next.Text);
  }
  return output.ToString();
 }

 internal static Box? CopyIndicator(Box[] occupied, Box viewport, double pointerY, double scale)
 {
  if (occupied.Length == 0) return null;
  var area = EnclosingBox(occupied);
  var size = Math.Round(18 * scale);
  var gap = Math.Ceiling(6 * scale);
  var left = Math.Ceiling(viewport.X);
  var top = Math.Ceiling(viewport.Y);
  var right = Math.Floor(viewport.Right) - size;
  var bottom = Math.Floor(viewport.Bottom) - size;
  if (right < left || bottom < top) return null;

  var y = Math.Clamp(Math.Round(pointerY - size / 2), top, bottom);
  var x = Math.Clamp(Math.Floor(area.Right) - size, left, right);
  if (Math.Ceiling(area.Right) + gap <= right)
   return new Box(Math.Ceiling(area.Right) + gap, y, size, size);
  if (Math.Floor(area.X) - gap - size >= left)
   return new Box(Math.Floor(area.X) - gap - size, y, size, size);
  if (Math.Floor(area.Y) - gap - size >= top)
   return new Box(x, Math.Floor(area.Y) - gap - size, size, size);
  if (Math.Ceiling(area.Bottom) + gap <= bottom)
   return new Box(x, Math.Ceiling(area.Bottom) + gap, size, size);
  return null;
 }

 private static Box EnclosingBox(Box[] boxes)
 {
  var left = boxes.Min(box => box.X);
  var top = boxes.Min(box => box.Y);
  return new(left, top, boxes.Max(box => box.Right) - left, boxes.Max(box => box.Bottom) - top);
 }
 public static Detection SelectOcrParagraph(IEnumerable<DetectedText> lines, Request request)
 {
  var rows = lines.Select(line => (Text: line, Box: request.Scope is { } scope ? line.Bounds[0].Intersect(scope) : line.Bounds[0]))
      .Where(row => row.Box.Valid).OrderBy(row => row.Box.Y).ThenBy(row => row.Box.X).ToArray();
  var picked = Pick(rows.Select(row => row.Box), request.X, request.Y);
  if (picked is not { } focus)
   return new(Source:"OCR",Scope:request.Scope,ScopeId:request.ScopeId);

  static bool Adjacent(Box upper, Box lower)
  {
   var height = Math.Max(upper.Height, lower.Height);
   var shorter = Math.Min(upper.Height, lower.Height);
   var overlap = Math.Min(upper.Right, lower.Right) - Math.Max(upper.X, lower.X);
   var gap = lower.Y - upper.Bottom;
   return (overlap > 0 || Math.Abs(upper.X - lower.X) <= height * 0.65)
    && lower.Y > upper.Y && gap >= -shorter * 0.25 && gap <= height * (shorter < height * 0.75 ? 0.9 : 0.8);
  }

  var index = Array.FindIndex(rows, row => row.Box == focus);
  var paragraph = new List<(DetectedText Text, Box Box)> { rows[index] };
  for (int i = index - 1; i >= 0; i--)
   if (Adjacent(rows[i].Text.Bounds[0], paragraph[0].Text.Bounds[0])) paragraph.Insert(0, rows[i]);
  for (int i = index + 1; i < rows.Length; i++)
   if (Adjacent(paragraph[^1].Text.Bounds[0], rows[i].Text.Bounds[0])) paragraph.Add(rows[i]);
  return new(focus,"OCR",Lines:paragraph.Select(row => row.Box).ToArray(),Scope:request.Scope,
      ScopeId:request.ScopeId,TextParts:paragraph.Select(row => row.Text).ToArray());
 }
 public static Box? VisibleRegion(Box scope,IEnumerable<Box> occluders,double x,double y) {
  if(!scope.Contains(x,y,0)) return null;
  foreach(var other in occluders) {
   var overlap=scope.Intersect(other);
   if(overlap.Width<=0 || overlap.Height<=0) continue;
   if(overlap.Contains(x,y,0)) return null;
   var candidates=new[]{new Box(scope.X,scope.Y,overlap.X-scope.X,scope.Height),new Box(overlap.Right,scope.Y,scope.Right-overlap.Right,scope.Height),new Box(scope.X,scope.Y,scope.Width,overlap.Y-scope.Y),new Box(scope.X,overlap.Bottom,scope.Width,scope.Bottom-overlap.Bottom)};
   var visible=candidates.Where(b=>b.Contains(x,y,0)).OrderByDescending(b=>b.Width*b.Height).Cast<Box?>().FirstOrDefault();
   if(visible==null) return null;
   scope=visible.Value;
  }
  return scope;
 }
}
public sealed record Request(string Kind, int X, int Y, string? Image = null, int OriginX = 0, int OriginY = 0, long TargetWindow=0, Box? Scope=null, string? ScopeId=null);
public sealed record DetectedText(string Text, Box[] Bounds)
{
 // 下線は画面境界で切り取られる。文字矩形の端数・わずかな張り出しも同じ行とみなす。
 public bool Fits(Box visible, IReadOnlyList<Box> markedRows) => Bounds.Length > 0 && Bounds.All(box =>
  visible.Encloses(box, 2) && markedRows.Any(row => row.Encloses(box, 2)));
}
public sealed record Detection(Box? Bounds = null, string Source = "", string? Error = null, bool Sensitive = false, Box[]? Lines = null, Box? Scope=null, string? ScopeId=null, string? UiaDetail=null, DetectedText[]? TextParts=null);
public static class DetectionGate
{
 public static bool Accept(Box? bounds, bool enabled, bool closing, int requestGeneration, int currentGeneration, long sourceWindow, long liveWindow, long sourceForeground, long liveForeground, double x, double y, double requestY, double scale) =>
  enabled && !closing && requestGeneration==currentGeneration && sourceWindow==liveWindow && sourceForeground==liveForeground && bounds is {} box && Geometry.NearText(box,x,y) && Math.Abs(y-requestY)<12*scale;
}
public static class ActivationGate
{
 public static bool Active(bool enabled,bool ctrlOnly,bool ctrlDown)=>enabled || (ctrlOnly && ctrlDown);
}
