using LiveTextMarker;
int passed=0;
void Check(bool value,string label) { if(!value) throw new Exception(label); Console.WriteLine("PASS "+label); passed++; }
var lines=new[]{new Box(-1500,100,700,30),new Box(-1500,150,300,30),new Box(0,0,0,0)};
Check(Geometry.Pick(lines,-1200,115)==lines[0],"negative monitor coordinates");
Check(Geometry.Pick(lines,-1300,162)==lines[1],"switch to next line");
Check(Geometry.Pick(lines,-1100,162)==null,"reject whitespace to right of text");
Check(Geometry.Pick(lines,-1300,140)==null,"reject between lines");
Check(Geometry.Pick(lines,800,500)==null,"reject distant nearest line");
Check(!new Box(double.NaN,0,10,10).Valid,"reject invalid provider coordinates");
Check(Geometry.Underline(lines[0],new Box(-1920,0,1920,1080),1.5,3,3)==new Box(-1500,135,700,5),"150 percent DPI thickness and offset");
Check(Geometry.Underline(new Box(-10,100,100,20),new Box(0,0,1920,1080),1,3,3)==new Box(0,123,90,3),"clip underline to screen");
Check(Geometry.Pick(new[]{new Box(0,0,50,20),new Box(0,0,500,20)},20,10)?.Width==50,"prefer narrow overlapping line");
Check(!new Box(0,0,-10,20).Contains(0,0),"negative width rejected");
var candidate=new Box(10,10,200,30);
bool Gate(bool enabled=true,bool closing=false,int currentGen=1,long liveWindow=10,long liveForeground=20,double y=20)=>DetectionGate.Accept(candidate,enabled,closing,1,currentGen,10,liveWindow,20,liveForeground,50,y,20,1);
Check(Gate(),"accept current result");
Check(!Gate(enabled:false),"discard after pause");
Check(!Gate(closing:true),"discard after close");
Check(!Gate(currentGen:2),"discard obsolete generation");
Check(!Gate(liveWindow:11),"discard after pointer changes windows");
Check(!Gate(liveForeground:21),"discard after foreground switch");
Check(!Gate(y:35),"discard stale result after vertical movement");
Check(!DetectionGate.Accept(null,true,false,1,1,10,10,20,20,50,20,20,1),"no line clears detection");
var fragments=new[]{new Box(10,10,70,20),new Box(80,10,150,20),new Box(10,40,20,20),new Box(500,10,80,20)};
var merged=Geometry.MergeRows(fragments);
Check(merged.Length==3,"keep wrapped row and separate column");
Check(merged[0]==new Box(10,10,220,20),"merge inline fragments through end of line");
Check(Geometry.Pick(merged,15,50)==new Box(10,40,20,20),"recognize short final wrapped line");
Check(Geometry.Underline(new Box(10,10,220,20),new Box(0,0,1920,1080),1.5,3,-2.5).Y==26,"fractional negative vertical adjustment");
Check(!ActivationGate.Active(false,false,true),"Ctrl shortcut disabled while paused");
Check(ActivationGate.Active(false,true,true),"Ctrl works independently while paused");
Check(!ActivationGate.Active(false,true,false),"Ctrl release hides while paused");
Check(ActivationGate.Active(true,true,false),"continuous activation independent of Ctrl release");
Check(ActivationGate.Active(true,false,false),"continuous mode without Ctrl");
Check(ActivationGate.Active(true,true,false),"started mode stays active after release");
Check(ActivationGate.Active(true,true,true),"Ctrl mode active while held");
Check(Geometry.Highlight(new Box(-10,20,120,30),new Box(0,0,100,100))==new Box(0,20,100,30),"highlight covers text and clips to monitor");
Check(Geometry.Mark(new Box(-10,20,120,30),new Box(0,0,100,100),true,1,3,-2)==new Box(0,20,100,30),"mark uses highlight geometry");
Check(Geometry.Mark(new Box(10,20,120,30),new Box(0,0,200,100),false,1,3,-2)==new Box(10,48,120,3),"mark uses underline geometry");
Check(Geometry.HighlightAlpha(16)==41,"default highlight remains 84 percent transparent");
Check(Geometry.HighlightAlpha(100)==77,"prevent fully opaque highlight");
Check(Geometry.HighlightAlpha(0)==20,"minimum visible highlight");
var frame=new Box(100,100,300,200);
var scoped=Geometry.ClipRows(new[]{new Box(0,120,900,20),new Box(500,120,100,20),new Box(120,350,100,20)},frame);
Check(scoped.Length==1 && scoped[0]==new Box(100,120,300,20),"clip oversized provider row and exclude neighboring frames");
Check(Geometry.VisibleRegion(frame,new[]{new Box(300,90,100,300)},150,130)==new Box(100,100,200,200),"exclude overlapping right window");
Check(Geometry.VisibleRegion(frame,new[]{new Box(50,90,100,300)},200,130)==new Box(150,100,250,200),"exclude overlapping left window");
Check(Geometry.VisibleRegion(frame,new[]{new Box(200,100,100,200)},250,130)==null,"reject pointer hidden by another window");
Check(Geometry.VisibleRegion(frame,new[]{new Box(400,100,100,200)},150,130)==frame,"adjacent window does not shrink target");
Check(Geometry.VisibleRegion(frame,new[]{new Box(299,100,1,200)},150,130)?.Right==299,"exclude even one pixel overlap");
Check(Geometry.VisibleRegion(frame,new[]{new Box(300,90,100,300),new Box(50,90,100,300)},200,130)==new Box(150,100,150,200),"exclude windows on both sides");
Check(Geometry.VisibleRegion(frame,Array.Empty<Box>(),500,130)==null,"reject pointer outside frame");
var messageScope=new Box(460,140,260,38);
var discordRows=Geometry.ClipRows(new[]{new Box(690,120,30,18),new Box(460,140,250,18),new Box(460,158,80,18),new Box(60,140,280,18),new Box(460,205,470,18)},messageScope);
Check(discordRows.Length==2,"Discord paragraph excludes timestamp, sidebar and input field");
Check(discordRows[1]==new Box(460,158,80,18),"Discord message keeps final wrapped line");
var lineFrame=new Box(0,0,300,100);
Check(Geometry.Underline(new Box(10,50,200,20),lineFrame,1,3,-2).Height==3 && Geometry.Underline(new Box(10,80,200,20),lineFrame,1,3,-2).Height==3,"last line keeps thickness at frame bottom");
Check(Geometry.Underline(new Box(10,80,200,20),lineFrame,1,3,-2).Bottom==100,"move full underline inside frame");
Check(Geometry.Underline(new Box(10,80,200,20),lineFrame,1.5,3,-2).Height==5,"fractional DPI uses fixed integer thickness");
Check(Geometry.Underline(new Box(10,10,200,20),new Box(0,0,300,2),1,3,0)==default,"hide when full thickness cannot fit");
var visibleText = new Box(0,0,200,60);
var markedParts = new[] {
    new DetectedText("日本語", new[] { new Box(10,10,80,15) }),
    new DetectedText("English", new[] { new Box(10,26,80,15) }),
    new DetectedText("領域外", new[] { new Box(10,50,80,15) })
};
var displayed = Geometry.ClipRows(markedParts.SelectMany(part => part.Bounds), visibleText);
Check(Geometry.MarkedText(markedParts,visibleText,displayed,visibleText) == string.Join(Environment.NewLine,"日本語","English"),"copy fully displayed rows in order");
Check(Geometry.MarkedText(new[] { new DetectedText("段落",new[] { markedParts[0].Bounds[0],markedParts[2].Bounds[0] }) },visibleText,displayed,visibleText) == "","omit a UIA paragraph with out-of-scope rectangles");
var ocr = Geometry.SelectOcrParagraph(new[] {
    markedParts[0], markedParts[1],
    new DetectedText("隣の列",new[] { new Box(100,10,80,15) }),
    new DetectedText("次の段落",new[] { new Box(10,55,80,15) })
}, new Request("ocr",20,15,Scope:visibleText));
Check(ocr.Lines?.Length==2 && Geometry.MarkedText(ocr.TextParts!,visibleText,ocr.Lines,visibleText) == string.Join(Environment.NewLine,"日本語","English"),"OCR keeps adjacent lines in the pointed column and excludes separate paragraphs");
var bubble = new Box(22,17,619,173);
var screenshotRows = new[] {
    new DetectedText("検知した部分のテキス", new[] { new Box(42,35,577,18) }),
    new DetectedText("トをコピーする機能を上", new[] { new Box(42,63,570,18) }),
    new DetectedText("に並べる。", new[] { new Box(42,91,74,18) }),
    new DetectedText("OCRエンジンを変更し", new[] { new Box(42,119,564,18) }),
    new DetectedText("てください。実装がわかりま", new[] { new Box(42,147,555,18) }),
    new DetectedText("す。", new[] { new Box(42,180,19,11) })
};
var bubbleDetection = Geometry.SelectOcrParagraph(screenshotRows,new Request("ocr",52,40,Scope:bubble));
Check(bubbleDetection.Lines?.Length==6,"OCR includes a short last row");
var joined = "検知した部分のテキストをコピーする機能を上に並べる。" + Environment.NewLine + "OCRエンジンを変更してください。実装がわかります。";
Check(Geometry.MarkedText(bubbleDetection.TextParts!,bubble,bubbleDetection.Lines!,bubble)==joined,"join full-width wraps, preserve the short-line break and retain a clipped-by-one-pixel tail");
Check(Geometry.MarkedText(screenshotRows,bubble,bubbleDetection.Lines![..^1],bubble).EndsWith("ま"),"do not copy the tail if its overlay is hidden");
var wideFrame = new Box(0,0,1000,300);
Check(Geometry.MarkedText(screenshotRows,wideFrame,screenshotRows.SelectMany(part=>part.Bounds).ToArray(),wideFrame)==joined,"infer the text column when the element is wider than the lines");
var english = new[] {
    new DetectedText("An English", new[] { new Box(10,5,175,14) }),
    new DetectedText("sentence.", new[] { new Box(10,25,60,14) })
};
Check(Geometry.MarkedText(english,visibleText,english.SelectMany(part=>part.Bounds).ToArray(),visibleText)=="An English sentence.","insert one word space when joining Latin text");
var copyRow = new Box(30, 30, 100, 20);
var copyArea = new Box(0, 0, 190, 100);
Check(Geometry.CopyIndicator(new[] { copyRow }, copyArea, 40, 1) == new Box(136, 31, 18, 18), "check right of copied text");
Check(Geometry.CopyIndicator(new[] { copyRow }, new Box(0, 0, 130, 90), 40, 1) == new Box(6, 31, 18, 18), "check at right screen edge");
Check(Geometry.CopyIndicator(new[] { copyRow }, new Box(30, 0, 100, 70), 40, 1) == new Box(112, 6, 18, 18), "check above a full row");
var occupied = new[] { copyRow, new Box(30, 68, 100, 3) };
Check(Geometry.CopyIndicator(occupied, new Box(30, 30, 100, 80), 40, 1) == new Box(112, 77, 18, 18), "check below offset underline");
Check(Geometry.CopyIndicator(new[] { copyRow }, copyRow, 40, 1) == null, "no space for check");
Check(Geometry.CopyIndicator(Array.Empty<Box>(), copyArea, 40, 1) == null, "no visible row for check");
Check(Geometry.CopyIndicator(new[] { new Box(-400, 0, 150, 40) }, new Box(-400, 0, 250, 120), 1, 1.5) == new Box(-241, 0, 27, 27), "check at 150 percent on left monitor");
Console.WriteLine($"{passed} checks passed.");
