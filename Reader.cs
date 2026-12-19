sealed partial class Browser
{
    Process narrator;
    string article="";
    void StopSpeech(){
        var speaking=narrator;narrator=null;
        if(speaking==null)return;
        try{if(!speaking.HasExited)speaking.Kill();}
        catch(InvalidOperationException){}
        catch(System.ComponentModel.Win32Exception){}
    }
    async Task ReadArticle(){
        article="";StopSpeech();
        var p=current;
        if(p?.Core==null||Site==""||Mode=="Lockdown"||!Policy(p.Url).Scripts){Log("Open an HTTPS article with scripts enabled.");return;}
        var url=p.Url;
        var raw=await p.Core.ExecuteScriptAsync("""
            (()=>{
              const candidates=[...document.querySelectorAll('article,main,[role=main]')].slice(0,30);
              const measure=e=>[...e.querySelectorAll('p')].reduce((s,p)=>s+(p.textContent?.length||0),0);
              const best=candidates.map(e=>[e,measure(e)]).sort((a,b)=>b[1]-a[1])[0]?.[0]||document.body;
              if(!best)return '';
              let text='';
              for(const node of best.querySelectorAll('p,h2,h3,blockquote,li,pre')){
                if(node.closest('nav,aside,footer,form,script,style,[hidden],[aria-hidden=true], [role=navigation]')||
                   node.parentElement?.closest('li,blockquote')||!node.getClientRects().length)continue;
                const line=node.innerText.trim();
                if(line)text+=line+'\n\n';
                if(text.length>150000)break;
              }
              return text.trim().slice(0,150000)
            })()
            """);
        if(p!=current||p.Url!=url||Locked||panel!="reader")return;
        var body=raw.Length<1000000?JsonSerializer.Deserialize<string>(raw):null;
        if(string.IsNullOrWhiteSpace(body)){Log("No readable article text was found.");return;}
        article=body[..Math.Min(body.Length,150000)];
        Send(new{kind="article",title=p.Title,body=article,site=Site});
    }
    async Task SpeakArticle(int rate){
        if(article==""||panel!="reader"||Locked)return;
        StopSpeech();
        using var reader=new Process{StartInfo=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Transcript.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),Arguments="--read "+Math.Clamp(rate,-5,5)}};
        reader.Start();narrator=reader;
        try{
            await reader.StandardInput.WriteAsync(article);reader.StandardInput.Close();
            await reader.WaitForExitAsync();
            if(narrator==reader&&reader.ExitCode!=0)Log("Check that a local Windows speech voice is installed.");
        }catch(Exception ex)when(ex is IOException or InvalidOperationException){
            if(narrator==reader&&!closing&&!Locked)Log("Read aloud stopped. Check your Windows speech voice.");
        }
        finally{if(narrator==reader){narrator=null;Send(new{kind="speechEnd"});}}
    }
}
