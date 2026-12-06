using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;
using Sandplay.UI;
using Gree.UnityWebView;
namespace Sandplay.Core { }
namespace Sandplay.Data
{
    // The isolated host never uses locale templates.
    public static class RichReportDocument
    {
        [Serializable] public class TemplateHeading { }
    }
}
public class NativeRichHarness:MonoBehaviour
{
    string failure;RichReportEditor editor;WebViewObject web;
    void Clipboard(string args)
    {var p=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.dataPath+"/../clipboard",args){UseShellExecute=false,RedirectStandardOutput=true});p.WaitForExit();if(p.ExitCode!=0)throw new Exception("Clipboard helper failed");}
    void Key(KeyCode key,bool shift=false)
    {
        typeof(WebViewObject).GetMethod("ForwardMacEditingKey",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)
            .Invoke(web,new object[]{key,true,shift,false,false});
    }
    IEnumerator Snapshot(Action<RichReportEditor.Document> done){editor.Snapshot(done);yield return new WaitForSeconds(1);}
    void ContextAction(string target, string action)
    {
        web.EvaluateJS("(()=>{const target=document.querySelector('"+target+"');const box=target.getBoundingClientRect();"+
            "window.SandtrayReport.contextMenuAt(box.left+box.width/2,box.top+box.height/2);"+
            "document.querySelector('#report-context-menu [data-action=\""+action+"\"]').click();})();");
    }
    bool ContextPointerReachesReport()
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var handle = typeof(WebViewObject).GetMethod("ForwardPageContextClick", instance);
        var bounds = typeof(WebViewObject).GetField("rect", instance);
        var original = (Rect)bounds.GetValue(web);
        var rect = new Rect(70, 35, 400, 300);
        var callback = web.PageContextClick;
        var received = Vector2Int.zero;
        try
        {
            bounds.SetValue(web, rect);
            web.PageContextClick = (x, y) => received = new Vector2Int(x, y);
            foreach (var button in new[] { 1, 0 })
            {
                received = Vector2Int.zero;
                var guiPoint = new Vector2(rect.x + 30, Screen.height - rect.yMax + 40);
                if (!(bool)handle.Invoke(web, new object[] { EventType.MouseDown, button, button == 0, guiPoint }) ||
                    received != new Vector2Int(30, 40)) return false;
            }
            return true;
        }
        finally { web.PageContextClick = callback; bounds.SetValue(web, original); }
    }
    IEnumerator Start()
    {
        var canvas=new GameObject("Canvas",typeof(RectTransform),typeof(Canvas));canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
        var pane=new GameObject("Editor",typeof(RectTransform));pane.transform.SetParent(canvas.transform,false);
        var bounds=pane.GetComponent<RectTransform>();bounds.anchorMin=Vector2.zero;bounds.anchorMax=Vector2.one;bounds.offsetMin=bounds.offsetMax=Vector2.zero;
        editor=pane.AddComponent<RichReportEditor>();
        editor.Initialize(bounds,new RichReportEditor.Document {html="<p>Initial</p>",privateHtml="<p>Private notes</p>"},()=>true,null,null,error=>failure=error);
        float deadline=Time.realtimeSinceStartup+40;
        while(!editor.Ready&&failure==null&&Time.realtimeSinceStartup<deadline)yield return null;
        if(!editor.Ready){Finish("FAIL: "+(failure??"Native editor timed out"));yield break;}
        web=editor.GetComponentInChildren<WebViewObject>();
        if(!ContextPointerReachesReport()){Finish("FAIL: right-click and Control-click did not reach the WebView at the pointer");yield break;}
        web.EvaluateJS("document.querySelector('#public .tiptap').focus();");yield return new WaitForSeconds(.4f);
        Clipboard("text \"Clipboard pasted text\"");
        Key(KeyCode.A);yield return new WaitForSeconds(.3f);
        Key(KeyCode.V);yield return new WaitForSeconds(.8f);
        RichReportEditor.Document received=null;yield return Snapshot(value=>received=value);
        if(received==null||!received.text.Contains("Clipboard pasted text")){Finish("FAIL text paste: "+received?.html+" "+failure);yield break;}
        Key(KeyCode.A);yield return new WaitForSeconds(.2f);
        Key(KeyCode.B);yield return new WaitForSeconds(.3f);
        received=null;yield return Snapshot(value=>received=value);
        if(received==null||!received.html.Contains("<strong>")){Finish("FAIL Cmd B: "+received?.html);yield break;}
        Key(KeyCode.C);yield return new WaitForSeconds(.3f);
        var read=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.dataPath+"/../clipboard","read"){UseShellExecute=false,RedirectStandardOutput=true});string copied=read.StandardOutput.ReadToEnd();read.WaitForExit();
        if(!copied.Contains("Clipboard pasted text")){Finish("FAIL Cmd C: "+copied);yield break;}
        Key(KeyCode.X);yield return new WaitForSeconds(.3f);
        received=null;yield return Snapshot(value=>received=value);
        if(received==null||received.text.Trim()!=""){Finish("FAIL Cmd X: "+received?.html);yield break;}
        Key(KeyCode.Z);yield return new WaitForSeconds(.3f);
        received=null;yield return Snapshot(value=>received=value);
        if(received==null||!received.text.Contains("Clipboard pasted text")){Finish("FAIL Cmd Z: "+received?.html);yield break;}
        Key(KeyCode.Z,true);yield return new WaitForSeconds(.3f);
        received=null;yield return Snapshot(value=>received=value);
        if(received==null||received.text.Trim()!=""){Finish("FAIL Cmd Shift Z redo: "+received?.html);yield break;}
        Key(KeyCode.Z);yield return new WaitForSeconds(.3f);
        Key(KeyCode.A);yield return new WaitForSeconds(.2f);
        Key(KeyCode.I);yield return new WaitForSeconds(.2f);
        Key(KeyCode.U);yield return new WaitForSeconds(.3f);
        received=null;yield return Snapshot(value=>received=value);
        if(received==null||!received.html.Contains("<em>")||!received.html.Contains("<u>")){Finish("FAIL Cmd I/U: "+received?.html);yield break;}
        Clipboard("image "+Application.dataPath+"/../clipboard-image.png");
        web.SendMacEditingKey("\\uf703",124,1);yield return new WaitForSeconds(.2f);
        Key(KeyCode.V);yield return new WaitForSeconds(2);
        received=null;yield return Snapshot(value=>received=value);
        if(received==null||!received.html.Contains("data:image/png;base64,")){Finish("FAIL screenshot paste: "+received?.html);yield break;}
        Clipboard("text \"Right-click pasted text\"");
        web.EvaluateJS("window.SandtrayReport.load({html:'<p>Initial</p><p>Next</p>',nativeClipboard:true});window.scrollTo(0,0);");
        yield return new WaitForSeconds(.4f);
        ContextAction("#public p", "paste");
        yield return new WaitForSeconds(.6f);
        yield return Snapshot(value=>received=value);
        if(!received.text.Contains("Right-click pasted text")){Finish("FAIL context paste: "+received.html);yield break;}
        Clipboard("text sentinel");
        web.EvaluateJS("document.querySelector('.tiptap').editor.commands.selectAll();");
        ContextAction("#public p", "copy");
        yield return new WaitForSeconds(.4f);
        read=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.dataPath+"/../clipboard","read"){UseShellExecute=false,RedirectStandardOutput=true});copied=read.StandardOutput.ReadToEnd();read.WaitForExit();
        if(!copied.Contains("Right-click pasted text")){Finish("FAIL context copy: "+copied);yield break;}

        Clipboard("image "+Application.dataPath+"/../clipboard-image.png");
        ContextAction("#public p:last-child", "paste");
        yield return new WaitForSeconds(.8f);
        yield return Snapshot(value=>received=value);
        if(!received.html.Contains("data:image/png;base64,")){Finish("FAIL context image paste: "+received.html);yield break;}
        Clipboard("text sentinel");
        ContextAction("#public img", "copy");
        yield return new WaitForSeconds(.4f);
        read=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.dataPath+"/../clipboard","image-readable"){UseShellExecute=false,RedirectStandardOutput=true});copied=read.StandardOutput.ReadToEnd();read.WaitForExit();
        if(copied.Trim()!="yes"){Finish("FAIL context image copy did not make a system image available");yield break;}
        ContextAction("#public p", "paste");
        yield return new WaitForSeconds(.8f);
        yield return Snapshot(value=>received=value);
        if(received.html.Split(new[]{"<img"},StringSplitOptions.None).Length!=3){Finish("FAIL context image copy and paste: "+received.html.Substring(0,Math.Min(150,received.html.Length)));yield break;}
        web.EvaluateJS("const canvas=document.createElement('canvas');canvas.width=48;canvas.height=32;"+
            "window.SandtrayReport.load({nativeClipboard:true,html:'<img src=\"'+canvas.toDataURL('image/jpeg')+'\"><p>After</p>'});window.scrollTo(0,0);");
        yield return new WaitForSeconds(.5f);
        Clipboard("text sentinel");
        ContextAction("#public img", "copy");
        yield return new WaitForSeconds(.5f);
        read=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.dataPath+"/../clipboard","image-readable"){UseShellExecute=false,RedirectStandardOutput=true});copied=read.StandardOutput.ReadToEnd();read.WaitForExit();
        if(copied.Trim()!="yes"){Finish("FAIL copied JPEG snip was not readable as a system image");yield break;}
        Finish("PASS: macOS right-click and Control-click, clipboard shortcuts, text and PNG round-trip, and native PNG/JPEG clipboard images.");
    }
    void Finish(string text){File.WriteAllText(Application.dataPath+"/../shortcuts-result.txt",text);Debug.Log(text);
#if UNITY_EDITOR
        UnityEditor.EditorApplication.Exit(text.StartsWith("PASS")?0:1);
#endif
    }
}
