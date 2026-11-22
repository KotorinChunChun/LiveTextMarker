using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Drawing;
namespace LiveTextMarker;
internal sealed class Detector(string? ocrCache = null) : IDisposable
{
 private readonly Lazy<OneOcr> engine = new(() => new OneOcr(ocrCache));
 public Detection Uia(Request request)
 {
  int x=request.X,y=request.Y;
  Box? scope=null; string? scopeId=null; bool hasTextPattern=false;
  try {
   var element=AutomationElement.FromPoint(new System.Windows.Point(x,y));
   var target=(nint)request.TargetWindow;
   var pointedWindow=Native.GetAncestor(Native.WindowFromPoint(new Native.POINT { X=x,Y=y }),2);
   if(target==0) target=pointedWindow;
   if(target!=pointedWindow) return new(Error:"対象ウィンドウが変わりました。");
   Native.GetWindowThreadProcessId(target,out var targetPid);
   if(element.Current.ProcessId!=(int)targetPid) return new(Error:"対象ウィンドウが変わりました。");
   var node=element;
   for(int depth=0;node!=null && depth<24;depth++,node=TreeWalker.ControlViewWalker.GetParent(node)) {
    if(node.Current.ProcessId!=(int)targetPid) break;
    if(node.Current.IsPassword) return new(Sensitive:true);
    var type=node.Current.ControlType;
    bool frame=type==ControlType.CheckBox || type==ControlType.RadioButton || type==ControlType.ComboBox || type==ControlType.Spinner || type==ControlType.TabItem || type==ControlType.Tab || type==ControlType.Text || type==ControlType.Button || type==ControlType.Hyperlink || type==ControlType.ListItem || type==ControlType.TreeItem || type==ControlType.Document || type==ControlType.Edit || type==ControlType.Pane || type==ControlType.Group || type==ControlType.List || type==ControlType.DataGrid || type==ControlType.Table || type==ControlType.Tree || type==ControlType.Image || type==ControlType.Window;
    var r=node.Current.BoundingRectangle;
    var box=new Box(r.X,r.Y,r.Width,r.Height);
    if(frame && box.Contains(x,y,0)) { scope=box; scopeId=string.Join("-",node.GetRuntimeId()); break; }
   }
   if(scope==null) return new(Error:"対象フレームの領域を取得できません。");
   if(Native.DwmGetWindowAttribute(target,9,out var nativeRect,16)==0) scope=scope.Value.Intersect(new Box(nativeRect.Left,nativeRect.Top,nativeRect.Right-nativeRect.Left,nativeRect.Bottom-nativeRect.Top));
   if(!scope.Value.Contains(x,y,0)) return new(Error:"対象領域の外です。");
   if(request.Kind=="scope") return new(Scope:scope,ScopeId:scopeId);
   for(int depth=0;element!=null && depth<12;depth++,element=TreeWalker.ControlViewWalker.GetParent(element)) {
    if(element.Current.ProcessId!=(int)targetPid) break;
    if(element.Current.IsPassword) return new(Sensitive:true);
    if(!element.TryGetCurrentPattern(TextPattern.Pattern,out var pattern)) {
     if(string.Join("-",element.GetRuntimeId())==scopeId) break;
     continue;
    }
    hasTextPattern=true;
    var textPattern=(TextPattern)pattern;
    var range=textPattern.RangeFromPoint(new System.Windows.Point(x,y));
    var line=range.Clone(); line.ExpandToEnclosingUnit(TextUnit.Line);
    range.ExpandToEnclosingUnit(TextUnit.Paragraph);
    var text=range.GetText(16385);
    if(text.Length>16384 || range.GetBoundingRectangles().Length>40) { range=line; text=range.GetText(16385); }
    if(string.IsNullOrWhiteSpace(text)) continue;
    // UIA providers may return CRLF/CRCRLF for one logical character.
    // Trim only when moving the endpoint preserves every non-whitespace character.
    if(text.Length<16385) {
     foreach(var endpoint in new[]{TextPatternRangeEndpoint.End,TextPatternRangeEndpoint.Start}) {
      for(int step=0;step<64 && text.Length>0 && char.IsWhiteSpace(endpoint==TextPatternRangeEndpoint.End?text[^1]:text[0]);step++) {
       var trimmed=range.Clone();
       if(trimmed.MoveEndpointByUnit(endpoint,TextUnit.Character,endpoint==TextPatternRangeEndpoint.End?-1:1)==0) break;
       var nextText=trimmed.GetText(16385);
       if(nextText.Trim()!=text.Trim()) break;
       range=trimmed; text=nextText;
      }
     }
    }
    var textBounds=range.GetBoundingRectangles().Select(r=>new Box(r.X,r.Y,r.Width,r.Height)).ToArray();
    var boxes=Geometry.MergeRows(Geometry.ClipRows(textBounds,scope.Value));
    var picked=Geometry.Pick(boxes,x,y);
    if(picked!=null) return new(picked,"UI Automation",Lines:boxes,Scope:scope,ScopeId:scopeId,
        TextParts:GetVisibleText(textPattern,range));
    if(string.Join("-",element.GetRuntimeId())==scopeId) break;
   }
   return new(Scope:scope,ScopeId:scopeId,UiaDetail:hasTextPattern?"UIA文字範囲なし":"UIA要素取得・TextPatternなし");
  } catch(ElementNotAvailableException) { return new(); }
    catch(Exception ex) { return new(Error:"UI Automation: "+ex.GetType().Name,Scope:scope,ScopeId:scopeId); }
 }
 private static DetectedText[] GetVisibleText(TextPattern pattern, TextPatternRange range)
 {
  try {
   var parts=new List<DetectedText>();
   foreach(var visible in pattern.GetVisibleRanges()) {
    const TextPatternRangeEndpoint start=TextPatternRangeEndpoint.Start,end=TextPatternRangeEndpoint.End;
    if(visible.CompareEndpoints(end,range,start)<=0 || visible.CompareEndpoints(start,range,end)>=0) continue;
    var displayed=range.Clone();
    if(visible.CompareEndpoints(start,range,start)>0) displayed.MoveEndpointByRange(start,visible,start);
    if(visible.CompareEndpoints(end,range,end)<0) displayed.MoveEndpointByRange(end,visible,end);
    // 可視範囲の終端まで、画面の行ごとに文字と矩形を対応づける。
    var line=displayed.Clone();
    line.MoveEndpointByRange(end,line,start);
    for(int i=0;i<128 && line.CompareEndpoints(end,displayed,end)<0;i++) {
     var before=line.Clone();
     line.MoveEndpointByUnit(end,TextUnit.Line,1);
     if(line.CompareEndpoints(end,before,end)<=0 || line.CompareEndpoints(end,displayed,end)>0)
      line.MoveEndpointByRange(end,displayed,end);

     var text=line.GetText(16385);
     if(text.Length<=16384 && !string.IsNullOrWhiteSpace(text)) {
      var bounds=line.GetBoundingRectangles().Select(r=>new Box(r.X,r.Y,r.Width,r.Height)).Where(b=>b.Valid).ToArray();
      if(bounds.Length>0) parts.Add(new(text.Trim(),bounds));
     }
     line.MoveEndpointByRange(start,line,end);
    }
   }
   return parts.ToArray();
  } catch(InvalidOperationException) { return Array.Empty<DetectedText>(); }
    catch(System.Runtime.InteropServices.COMException) { return Array.Empty<DetectedText>(); }
 }
 public Detection Ocr(Request req)
 {
  try {
   using var stream=new MemoryStream(Convert.FromBase64String(req.Image!));
   using var bitmap=new Bitmap(stream);
   return Geometry.SelectOcrParagraph(engine.Value.Recognize(bitmap,req.OriginX,req.OriginY),req);
  } catch(FileNotFoundException ex) when (ex.FileName == null) { return new(Error:ex.Message); }
    catch(Exception ex) { return new(Error:"OneOCRを実行できませんでした（"+ex.GetType().Name+"）。Snipping Toolを確認してください。"); }
 }
 public void Dispose()
 {
  if(engine.IsValueCreated) engine.Value.Dispose();
 }
}
