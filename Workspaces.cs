using static Native;
record SavedTab(string Url,string Group,bool Pin,bool Active);
record SavedWindow(string Container,List<SavedTab> Tabs);
sealed partial class Browser
{
    IEnumerable<Browser> Windows()=>Application.OpenForms.OfType<Browser>().Where(w=>w.root==root&&w.ready&&!w.closing&&!w.Locked);
    List<SavedWindow> CaptureWindows()=>Windows().Where(w=>!w.Private&&w.profile==profile)
        .OrderBy(w=>w.Owner==null?0:1)
        .Select(w=>new SavedWindow(w.container,w.pages.Where(t=>!t.Private&&Valid(t.Url))
            .Select(t=>new SavedTab(t.Url,t.Group,t.Pin,t==w.current)).ToList()))
        .Where(w=>w.Tabs.Count>0).ToList();
    static bool CanRecover(bool privateWindow,string mode)=>RecoveryAllowed(privateWindow,mode);
    static SavedWindow MainWindow(List<SavedWindow> windows){
        var main=windows.FirstOrDefault(w=>w.Container=="");
        if(main!=null)windows.Remove(main);
        return main;
    }
    // Validation of a saved snapshot. The keep/drop decisions come from project_x_core (src/tabs.rs): every valid tab
    // survives, in order, with its active flag. There is no tab limit; restored tabs stay lazy until selected.
    static List<SavedWindow> SafeWindows(IEnumerable<SavedWindow> windows){
        var list=(windows??Array.Empty<SavedWindow>()).Where(w=>w!=null).ToList();
        var tabs=list.SelectMany(w=>w.Tabs??new List<SavedTab>()).ToList();
        var flags=tabs.Select(t=>(byte)(t==null?0:(Valid(t.Url)?1:0)|(t.Group is {Length:<=80}?2:0)|(t.Active?4:0))).ToArray();
        var ok=list.Select(w=>w.Tabs!=null&&(w.Container==""||Containers.Contains(w.Container))).ToArray();
        var (keep,kept)=RecoveryPlan(ok,list.Select(w=>w.Tabs?.Count??0).ToArray(),flags);
        var result=new List<SavedWindow>();
        int at=0;
        for(int w=0;w<list.Count;w++){
            var source=list[w].Tabs??new List<SavedTab>();
            var chosen=new List<SavedTab>();
            for(int i=0;i<source.Count;i++,at++){
                byte k=keep[at];
                if((k&1)==0)continue;
                var t=source[i];
                chosen.Add(t with{Group=(k&2)!=0?t.Group:"",Active=(k&4)!=0});
            }
            if(kept[w])result.Add(new(list[w].Container,chosen));
        }
        return result;
    }
    void SaveRecovery(){
        if(Owner!=null||Private||Locked)return;
        var next=On("restore")&&!On("clearExit")?SafeWindows(CaptureWindows()):new();
        if(profile.Session.Count==0&&profile.Recovery.Count==next.Count&&profile.Recovery.Zip(next)
            .All(pair=>pair.First?.Tabs!=null&&pair.First.Container==pair.Second.Container&&pair.First.Tabs.SequenceEqual(pair.Second.Tabs)))return;
        profile.Recovery=next;
        profile.Session.Clear();SaveSoon();
    }
    void LoadTabs(SavedWindow window){
        _=ContainerPath(root,window.Container);
        container=window.Container;
        foreach(var tab in window.Tabs.Where(t=>Valid(t.Url)))AddRestored(tab);
    }
    // The main window adds a large snapshot in batches and yields between them so the shell stays responsive.
    async Task LoadTabsAsync(SavedWindow window){
        _=ContainerPath(root,window.Container);
        container=window.Container;
        int added=0,batch=Math.Max(1,RestoreBatch);
        foreach(var tab in window.Tabs.Where(t=>Valid(t.Url)).ToList()){
            AddRestored(tab);
            if(++added%batch==0)await Task.Yield();
        }
    }
    void AddRestored(SavedTab tab){
        var page=Make(tab.Url);
        page.Title=new Uri(tab.Url).IdnHost;page.Group=tab.Group;page.Pin=tab.Pin;
        pages.Add(page);
        if(tab.Active)restoreActive=page;
    }
    Page restoreActive;
    // Set before Show on a spawned window; its Startup loads these tabs in batches.
    SavedWindow pendingRestore;
    void SpawnWindow(SavedWindow window){
        if(Private||Locked)return;
        var child=new Browser(root,false,test){profile=profile};
        // The child adds its tabs in 25-tab batches during its own startup, like the main window.
        child.pendingRestore=window;
        Browser owner=this;
        while(owner.Owner is Browser parent)owner=parent;
        child.Show(owner);
    }
    void Workspace(string op,string name){
        if(IsPrivate(current))return;
        name=name.Trim();
        if(op=="save"){
            if(name.Length is 0 or >48||name.Any(char.IsControl))throw new InvalidDataException("Enter a workspace name of up to 48 characters.");
            var windows=CaptureWindows();
            if(windows.Count==0)throw new InvalidDataException("Open an HTTPS page in a regular window first.");
            if(profile.Workspaces.ContainsKey(name)&&!Confirm("Replace this workspace?"))return;
            profile.Workspaces[name]=windows;Save();
        }
        if(op=="remove"&&Confirm("Delete this saved workspace?")){profile.Workspaces.Remove(name);Save();}
        if(op=="restore"&&profile.Workspaces.TryGetValue(name,out var saved))
            foreach(var w in SafeWindows(saved))SpawnWindow(w);
        Send(new{kind="spaces",items=profile.Workspaces.Select(x=>new{name=x.Key,windows=SafeWindows(x.Value).Count,tabs=SafeWindows(x.Value).Sum(w=>w.Tabs.Count)}),restore=On("restore")});
    }
    void Palette(){
        var windows=IsPrivate(current)?new[]{this}:Windows().Where(w=>w.profile==profile).ToArray();
        Send(new{kind="palette",commands=KeysMap.Values.Append("archive").Concat(BuiltInCommands()).Distinct(),
            tabs=windows.SelectMany(w=>w.pages.Where(t=>t.Private==IsPrivate(current)).Select(t=>new{w.windowId,t.Id,t.Title,t.Url,t.Group,w.container})),
            history=IsPrivate(current)?Array.Empty<Visit>():profile.History.ToArray(),
            marks=IsPrivate(current)?Array.Empty<Mark>():profile.Marks.ToArray()});
    }
    IEnumerable<string> BuiltInCommands(){
        if(Ext("extAiSidebar"))yield return "aiSidebar";
        if(Ext("extOneTab")&&!IsPrivate(current)){yield return "oneTab";yield return "oneTabList";}
    }
    readonly string windowId=Guid.NewGuid().ToString("N");
    async Task SwitchTab(string window,int id){
        var w=Windows().FirstOrDefault(b=>b.windowId==window&&(b==this||(!IsPrivate(current)&&b.profile==profile)));
        var tab=w?.pages.Find(t=>t.Id==id&&t.Private==IsPrivate(current));
        if(tab==null)return;
        if(w.WindowState==FormWindowState.Minimized)w.WindowState=FormWindowState.Normal;
        w.Activate();await w.ActivatePage(tab);
    }
}
