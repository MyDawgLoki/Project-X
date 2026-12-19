static class Native
{
    const string Core="project_x_core.dll";
    [DllImport(Core)] public static extern int consent(IntPtr hwnd);
    [DllImport(Core)] public static extern nuint configure([MarshalAs(UnmanagedType.LPUTF8Str)]string extra,[MarshalAs(UnmanagedType.LPUTF8Str)]string sites);
    [DllImport(Core)] public static extern int blocked([MarshalAs(UnmanagedType.LPUTF8Str)]string host,[MarshalAs(UnmanagedType.LPUTF8Str)]string site);
    [DllImport(Core)] public static extern int tracking_key([MarshalAs(UnmanagedType.LPUTF8Str)]string key);
    [DllImport(Core)] public static extern int can_sleep(uint flags,ulong idle,uint delay);
    [DllImport(Core)] public static extern uint permissions(uint mode,uint external,uint required,uint connected);
    [DllImport("libsodium.dll")] static extern int sodium_init();
    [DllImport("libsodium.dll")] static extern int crypto_pwhash(byte[] output,ulong count,byte[] password,ulong length,byte[] salt,ulong ops,nuint memory,int algorithm);
    public static byte[] Derive(string phrase,byte[] salt)
    {
        if(salt.Length!=16 || sodium_init()<0)throw new CryptographicException();
        byte[] bytes=Encoding.UTF8.GetBytes(phrase),result=new byte[32];
        try {
            if(crypto_pwhash(result,32,bytes,(ulong)bytes.Length,salt,3,64*1024*1024,2)!=0)throw new CryptographicException();
            return result;
        } finally {CryptographicOperations.ZeroMemory(bytes);}
    }
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam);
    // Rounded WebView2 viewport and Windows 11 window corners.
    [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32.dll")] [return:MarshalAs(UnmanagedType.Bool)] public static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr hwnd,IntPtr region,[MarshalAs(UnmanagedType.Bool)]bool redraw);
    [DllImport("user32.dll")] public static extern int GetWindowRgn(IntPtr hwnd,IntPtr region);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    // ----- Wave 5: core logic in project_x_core (Rust). C# only marshals. -----
    // Strings come back as owned UTF-8 from Rust and are freed by px_string_free. Text containing NUL is refused
    // before marshaling so Rust always sees the whole value.
    const UnmanagedType U8=UnmanagedType.LPUTF8Str;
    [DllImport(Core)] static extern void px_string_free(IntPtr text);
    static string Take(IntPtr text){if(text==IntPtr.Zero)return null;try{return Marshal.PtrToStringUTF8(text);}finally{px_string_free(text);}}
    static bool Nul(string s)=>s!=null&&s.Contains('\0');
    // Local documents (src/local.rs)
    [DllImport(Core)] static extern IntPtr px_local_file([MarshalAs(U8)]string input);
    [DllImport(Core)] static extern int px_local_url([MarshalAs(U8)]string url);
    [DllImport(Core)] static extern int px_same_local([MarshalAs(U8)]string a,[MarshalAs(U8)]string b);
    [DllImport(Core)] static extern int px_looks_local([MarshalAs(U8)]string text);
    [DllImport(Core)] static extern IntPtr px_local_title([MarshalAs(U8)]string url);
    [DllImport(Core)] static extern int px_local_navigation([MarshalAs(U8)]string current,[MarshalAs(U8)]string expected,[MarshalAs(U8)]string target,uint flags);
    // Performance panel (src/perf.rs)
    [DllImport(Core)] public static extern int px_feature_kind([MarshalAs(U8)]string key);
    [DllImport(Core)] static extern int px_feature_number([MarshalAs(U8)]string key,[MarshalAs(U8)]string value,out int result);
    [DllImport(Core)] public static extern uint px_cpu_rate(int percent);
    [DllImport(Core)] static extern IntPtr px_net_conditions(int on,int kbps);
    [DllImport(Core)] public static extern int px_cpu_percent(long delta100ns,long elapsedMs,int processors);
    [DllImport(Core)] static extern void px_overlay_bounds(int left,int top,int width,int height,int cssWidth,int cssHeight,double scale,[Out]int[] result);
    [DllImport(Core)] static extern int px_overlay_content([MarshalAs(U8)]string w,[MarshalAs(U8)]string h,out int width,out int height);
    [DllImport(Core)] static extern long px_working_set_mb(int[] pids,nuint count);
    [DllImport(Core)] static extern ulong px_cpu_time(int[] pids,nuint count);
    [DllImport(Core)] static extern int px_trim(int[] pids,nuint count);
    [DllImport(Core)] public static extern IntPtr px_job_create();
    [DllImport(Core)] public static extern int px_job_cap(IntPtr job,int percent);
    [DllImport(Core)] public static extern int px_job_query(IntPtr job,out uint flags,out uint rate);
    [DllImport(Core)] public static extern int px_job_assign(IntPtr job,int pid,int jobReady);
    [DllImport(Core)] public static extern int px_priority_normal(int pid);
    [DllImport(Core)] public static extern int px_handle_close(IntPtr handle);
    // Extension, vault, calendar, weather and import helpers (src/helpers.rs)
    [DllImport(Core)] static extern IntPtr px_popup_path([MarshalAs(U8)]string popup);
    [DllImport(Core)] static extern int px_extension_id([MarshalAs(U8)]string id);
    [DllImport(Core)] static extern int px_archive_host([MarshalAs(U8)]string host);
    [DllImport(Core)] static extern IntPtr px_login_domain([MarshalAs(U8)]string host);
    [DllImport(Core)] static extern int px_login_host_rank([MarshalAs(U8)]string saved,[MarshalAs(U8)]string page);
    [DllImport(Core)] static extern int px_text_ok([MarshalAs(U8)]string value,int max);
    [DllImport(Core)] static extern long px_release_day([MarshalAs(U8)]string date);
    [DllImport(Core)] static extern int px_release_visible([MarshalAs(U8)]string date,long today);
    [DllImport(Core)] static extern IntPtr px_geocode_url([MarshalAs(U8)]string place);
    [DllImport(Core)] static extern IntPtr px_forecast_url(double lat,double lon,int celsius);
    [DllImport(Core)] static extern int px_csv_header([MarshalAs(U8)]string name);

    // The file:/// address of an existing local .htm, .html, .pdf or .webp file, or null. Accepts a rooted
    // drive path or a host-less file:/// URL. UNC shares, file://server/, device paths (\\?\, \\.\),
    // alternate data streams, reserved device names, folders and every other file type are refused.
    public static string LocalFile(string input)=>input==null||Nul(input)?null:Take(px_local_file(input));
    // True for a host-less file:/// address of an allowed local type. Never touches the disk.
    public static bool LocalUrl(string url)=>url!=null&&!Nul(url)&&px_local_url(url)!=0;
    public static bool SameLocal(string a,string b)=>a!=null&&b!=null&&!Nul(a)&&!Nul(b)&&px_same_local(a,b)!=0;
    public static bool LooksLocalText(string text)=>text!=null&&!Nul(text)&&px_looks_local(text)!=0;
    public static string LocalFileTitle(string url)=>url==null||Nul(url)?null:Take(px_local_title(url));
    public static bool LocalNavigationAllowed(string current,string expected,string target,bool user,bool redirected,bool history)=>
        !Nul(current)&&!Nul(expected)&&!Nul(target)&&px_local_navigation(current,expected,target,(user?1u:0)|(redirected?2u:0)|(history?4u:0))!=0;
    public static bool FeatureNumber(string key,string value,out int result){result=0;return !Nul(value)&&px_feature_number(key,value,out result)!=0;}
    public static string NetConditionsJson(bool on,int kbps)=>Take(px_net_conditions(on?1:0,kbps));
    public static Rectangle OverlayRect(Rectangle area,Size css,double scale)
    {
        var r=new int[4];
        px_overlay_bounds(area.Left,area.Top,area.Width,area.Height,css.Width,css.Height,scale,r);
        return new Rectangle(r[0],r[1],r[2],r[3]);
    }
    public static bool OverlayContent(string w,string h,out Size size)
    {
        size=Size.Empty;
        if(Nul(w)||Nul(h)||px_overlay_content(w,h,out int width,out int height)==0)return false;
        size=new Size(width,height);return true;
    }
    public static long WorkingSetMb(IEnumerable<int> pids){var ids=pids.ToArray();return px_working_set_mb(ids,(nuint)ids.Length);}
    public static long CpuTime(IEnumerable<int> pids){var ids=pids.ToArray();return (long)px_cpu_time(ids,(nuint)ids.Length);}
    public static int TrimProcesses(IEnumerable<int> pids){var ids=pids.ToArray();return px_trim(ids,(nuint)ids.Length);}
    public static string PopupPathText(string popup)=>popup==null||Nul(popup)?null:Take(px_popup_path(popup));
    public static bool ExtensionId(string id)=>id!=null&&!Nul(id)&&px_extension_id(id)!=0;
    public static bool ArchiveHost(string host)=>host!=null&&!Nul(host)&&px_archive_host(host)!=0;
    public static string LoginDomain(string host)=>string.IsNullOrEmpty(host)||Nul(host)?"":Take(px_login_domain(host))??"";
    public static int LoginHostRank(string saved,string page)=>Nul(saved)||Nul(page)?-1:px_login_host_rank(saved,page);
    // At most max UTF-16 characters and no control characters (including NUL).
    public static bool TextOk(string value,int max)=>value!=null&&!Nul(value)&&px_text_ok(value,max)!=0;
    // Days since 0001-01-01 for an exact yyyy-MM-dd date, or -1.
    public static long ReleaseDay(string date)=>date==null||Nul(date)?-1:px_release_day(date);
    public static bool ReleaseVisible(string date,DateTime today)=>date==null||Nul(date)||px_release_visible(date,today.Date.Ticks/TimeSpan.TicksPerDay)!=0;
    public static string GeocodeAddress(string place)=>Take(px_geocode_url(Nul(place)?"":place));
    public static string ForecastAddress(double lat,double lon,bool celsius)=>Take(px_forecast_url(lat,lon,celsius?1:0));
    // 1 = website, 2 = username, 3 = password, 0 = another column.
    public static int CsvHeader(string name)=>name==null||Nul(name)?0:px_csv_header(name);

    // ----- Wave 6: v1.0.3 browser policy in project_x_core (src/adrules.rs, src/policy.rs) -----
    [DllImport(Core)] static extern int px_youtube_host([MarshalAs(U8)]string host);
    [DllImport(Core)] static extern int px_youtube_ad([MarshalAs(U8)]string host,[MarshalAs(U8)]string path);
    [DllImport(Core)] static extern int px_media_ad_host([MarshalAs(U8)]string host);
    [DllImport(Core)] static extern int px_social_ad_host([MarshalAs(U8)]string host);
    [DllImport(Core)] static extern int px_ad_skip_host([MarshalAs(U8)]string host);
    [DllImport(Core)] static extern int px_media_ad([MarshalAs(U8)]string scheme,[MarshalAs(U8)]string host,[MarshalAs(U8)]string path);
    [DllImport(Core)] static extern IntPtr px_permission_key([MarshalAs(U8)]string key);
    [DllImport(Core)] static extern int px_search_template_ok([MarshalAs(U8)]string url);
    [DllImport(Core)] static extern IntPtr px_search_url([MarshalAs(U8)]string template,[MarshalAs(U8)]string query);
    [DllImport(Core)] static extern IntPtr px_safe_name([MarshalAs(U8)]string name);
    [DllImport(Core)] static extern int px_local_folder([MarshalAs(U8)]string path);
    [DllImport(Core)] static extern IntPtr px_light_targets([MarshalAs(U8)]string targets,[MarshalAs(U8)]string legacy);
    [DllImport(Core)] static extern IntPtr px_light_target_names();
    [DllImport(Core)] static extern int px_light_has([MarshalAs(U8)]string list,[MarshalAs(U8)]string target);
    [DllImport(Core)] static extern int px_light_trim_cap([MarshalAs(U8)]string target);
    [DllImport(Core)] static extern IntPtr px_light_trim_caps_json();
    [DllImport(Core)] static extern IntPtr px_hint([MarshalAs(U8)]string key);
    [DllImport(Core)] static extern IntPtr px_hints_json();
    [DllImport(Core)] static extern IntPtr px_fps_values();
    [DllImport(Core)] static extern int px_fps_ok(int value);
    [DllImport(Core)] static extern double px_light_rect_tolerance();
    [DllImport(Core)] static extern int px_light_rects_match(double al,double at,double ar,double ab,double bl,double bt,double br,double bb,double tolerance);
    [DllImport(Core)] static extern int px_cookie_matches([MarshalAs(U8)]string host,[MarshalAs(U8)]string domain);
    [DllImport(Core)] static extern IntPtr px_filter_domains([MarshalAs(U8)]string data);
    [DllImport(Core)] static extern int px_breach_count([MarshalAs(U8)]string suffix,[MarshalAs(U8)]string body);
    [DllImport(Core)] static extern IntPtr px_client_label([MarshalAs(U8)]string name);
    [DllImport(Core)] static extern int px_public_host([MarshalAs(U8)]string host);
    [DllImport(Core)] static extern int px_can_recover(int privateWindow,[MarshalAs(U8)]string mode);
    // Ad layer: YouTube, streaming/audio and social host and path rules.
    public static bool YouTubeHost(string host)=>host!=null&&!Nul(host)&&px_youtube_host(host)!=0;
    public static bool YouTubeAdPath(string host,string path)=>host!=null&&path!=null&&!Nul(host)&&!Nul(path)&&px_youtube_ad(host,path)!=0;
    public static bool MediaAdSite(string host)=>!string.IsNullOrEmpty(host)&&!Nul(host)&&px_media_ad_host(host)!=0;
    public static bool SocialAdSite(string host)=>!string.IsNullOrEmpty(host)&&!Nul(host)&&px_social_ad_host(host)!=0;
    public static bool AdSkipSite(string host)=>!string.IsNullOrEmpty(host)&&!Nul(host)&&px_ad_skip_host(host)!=0;
    public static bool MediaAdRequest(string scheme,string host,string path)=>!Nul(scheme)&&!Nul(host)&&!Nul(path)&&px_media_ad(scheme,host,path)!=0;
    // Site permissions, search, downloads, cookies, filter lists, breach replies, MCP and recovery.
    public static string PermissionKey(string key)=>key==null||Nul(key)?key:Take(px_permission_key(key));
    public static bool SearchTemplateOk(string url)=>url!=null&&!Nul(url)&&px_search_template_ok(url)!=0;
    public static string SearchAddress(string template,string query)=>Take(px_search_url(template,(query??"").Replace("\0","")));
    public static string SafeFileName(string name)=>Take(px_safe_name((name??"").Replace("\0","")));
    public static bool LocalFolder(string path)=>path!=null&&!Nul(path)&&px_local_folder(path)!=0;
    // Wave 8: lighting targets. A null argument means the value is not saved; the legacy placement migrates to a list.
    // A NUL in one argument makes only that argument count as not saved, so a bad legacy value cannot discard a valid saved list.
    public static string LightTargets(string saved,string legacy){if(Nul(saved))saved=null;if(Nul(legacy))legacy=null;return Take(px_light_targets(saved,legacy))??"Perimeter,Address";}
    public static string[] LightTargetNames()=>(Take(px_light_target_names())??"").Split('\n',StringSplitOptions.RemoveEmptyEntries);
    // Wave 8b: trim thickness caps, hint texts and FPS choices come from project_x_core and are injected into the shell once.
    public static int? LightTrimCap(string target){if(string.IsNullOrEmpty(target)||Nul(target))return null;int cap=px_light_trim_cap(target);return cap>0?cap:null;}
    public static string LightTrimCapsJson()=>Take(px_light_trim_caps_json())??"{}";
    public static string Hint(string key)=>string.IsNullOrEmpty(key)||Nul(key)?null:Take(px_hint(key));
    public static string HintsJson()=>Take(px_hints_json())??"{}";
    public static int[] FpsValues()=>(Take(px_fps_values())??"").Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
    public static bool FpsOk(string value)=>value!=null&&int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n.ToString(CultureInfo.InvariantCulture)==value&&px_fps_ok(n)!=0;
    // Data the shell and overlay scripts read before hints.js runs.
    public static string ShellData()=>"window.PX_HINTS="+HintsJson()+";window.PX_TRIM_CAPS="+LightTrimCapsJson()+";window.PX_LIGHT_TARGETS="+JsonSerializer.Serialize(LightTargetNames())+";window.PX_FPS="+JsonSerializer.Serialize(FpsValues())+";\n";
    public static double LightRectTolerance(){var t=px_light_rect_tolerance();return t>0&&double.IsFinite(t)?t:2;}
    public static bool LightRectsMatch(double[] a,double[] b,double tolerance)=>a is {Length:4}&&b is {Length:4}&&px_light_rects_match(a[0],a[1],a[2],a[3],b[0],b[1],b[2],b[3],tolerance)!=0;
    public static bool LightHas(string list,string target)=>list!=null&&target!=null&&!Nul(list)&&!Nul(target)&&px_light_has(list,target)!=0;
    public static bool CookieScope(string host,string domain)=>host!=null&&domain!=null&&!Nul(host)&&!Nul(domain)&&px_cookie_matches(host,domain)!=0;
    // NUL becomes another control character so a line containing it is still refused as a whole.
    public static string[] FilterDomains(string data)=>string.IsNullOrEmpty(data)?Array.Empty<string>():
        (Take(px_filter_domains(data.Replace('\0','\u0001')))??"").Split('\n',StringSplitOptions.RemoveEmptyEntries);
    public static int BreachHits(string suffix,string body)=>suffix==null||body==null||Nul(suffix)?0:px_breach_count(suffix,body.Replace('\0','\u0001'));
    public static string McpClientLabel(string name)=>Take(px_client_label((name??"").Replace("\0","")));
    public static bool PublicHost(string host)=>host!=null&&!Nul(host)&&px_public_host(host)!=0;
    public static bool RecoveryAllowed(bool privateWindow,string mode)=>!Nul(mode)&&px_can_recover(privateWindow?1:0,mode)!=0;
    // ----- Wave 9: audit fixes in project_x_core (src/tabs.rs, src/persist.rs). C# creates tabs and windows only. -----
    [DllImport(Core)] static extern int px_onetab_restore(byte[] valid,nuint count,[Out]byte[] open);
    [DllImport(Core)] static extern int px_onetab_keep(byte[] created,nuint count,int locked,[Out]byte[] keep);
    [DllImport(Core)] static extern int px_onetab_collapse(byte[] locked,nuint count,nuint limit,[Out]byte[] evict);
    [DllImport(Core)] static extern nuint px_onetab_limit();
    [DllImport(Core)] static extern int px_recovery_plan(byte[] windowOk,uint[] counts,nuint windows,byte[] flags,nuint tabs,[Out]byte[] keepTabs,[Out]byte[] keepWindows);
    [DllImport(Core)] static extern nuint px_restore_batch();
    [DllImport(Core)] static extern IntPtr px_launch_encode([MarshalAs(U8)]string url,int privateMode);
    [DllImport(Core)] static extern IntPtr px_launch_decode([MarshalAs(U8)]string data,out int privateMode);
    [DllImport(Core)] static extern int px_launch_action(int privateMode,int hasUrl,int locked,int ready);
    [DllImport(Core)] static extern int px_home_resume(int exists,int selected,int locked);
    [DllImport(Core)] static extern ulong px_save_backoff_ms(uint failures);
    [DllImport(Core)] static extern int px_save_due(int dirty,int locked,uint failures,long nowMs,long retryAtMs,ulong seconds);
    [DllImport(Core)] static extern IntPtr px_cleanup_pending([MarshalAs(U8)]string pending,[MarshalAs(U8)]string attempted,[MarshalAs(U8)]string failed);
    [DllImport(Core)] static extern int px_exit_cleanup(int clearExit,int mainWindow,int privateWindow);
    [DllImport(Core)] static extern int px_closed_keep(long when,long since,long until,int everything);
    [DllImport(Core)] static extern int px_sync_guard([MarshalAs(U8)]string op,int selfSyncing,int otherSyncing);
    [DllImport(Core)] static extern int px_sync_step(int remote,int changed,int pending,int saltOk);
    [DllImport(Core)] static extern int px_sync_revision_ok(long incoming,long current);
    [DllImport(Core)] static extern long px_sync_next_revision(long current);
    [DllImport(Core)] static extern int px_sync_write_outcome(int lockHeld,int preMatch,int replacedMatch);
    [DllImport(Core)] static extern int px_sync_lock_stale(long ageMs);
    [DllImport(Core)] static extern IntPtr px_sync_conflict_name([MarshalAs(U8)]string stamp,[MarshalAs(U8)]string tag);
    static byte[] Bytes(IEnumerable<bool> values)=>values.Select(v=>v?(byte)1:(byte)0).ToArray();
    // OneTab: which entries Restore all opens, which stay afterwards (by entry, not by address) and what a collapse evicts.
    public static int OneTabLimitValue=>(int)px_onetab_limit();
    public static bool[] OneTabRestorePlan(IList<bool> valid){var open=new byte[valid.Count];px_onetab_restore(Bytes(valid),(nuint)valid.Count,open);return open.Select(b=>b!=0).ToArray();}
    public static bool[] OneTabKeep(IList<bool> created,bool locked,out bool deleteGroup){var keep=new byte[created.Count];deleteGroup=px_onetab_keep(Bytes(created),(nuint)created.Count,locked?1:0,keep)!=0;return keep.Select(b=>b!=0).ToArray();}
    // Null when the collection is full of locked groups: the collapse must be refused before anything changes.
    public static bool[] OneTabEvictions(IList<bool> locked,int limit){var evict=new byte[locked.Count];return px_onetab_collapse(Bytes(locked),(nuint)locked.Count,(nuint)limit,evict)<0?null:evict.Select(b=>b!=0).ToArray();}
    // Recovery and workspace validation: per tab 1 = keep, 2 = keep group, 4 = active. No tab limit.
    public static (byte[] Tabs,bool[] Windows) RecoveryPlan(bool[] windowOk,int[] counts,byte[] flags)
    {
        var tabs=new byte[flags.Length];var windows=new byte[windowOk.Length];
        px_recovery_plan(Bytes(windowOk),counts.Select(c=>(uint)c).ToArray(),(nuint)windowOk.Length,flags,(nuint)flags.Length,tabs,windows);
        return (tabs,windows.Select(b=>b!=0).ToArray());
    }
    public static int RestoreBatch=>(int)px_restore_batch();
    // Second launch: a versioned request that carries private mode, and what the running window does with it.
    public static string LaunchRequest(string url,bool privateMode)=>Nul(url)?null:Take(px_launch_encode(url??"",privateMode?1:0));
    public static string LaunchDecode(string data,out bool privateMode){privateMode=false;if(data==null||Nul(data))return null;var url=Take(px_launch_decode(data,out int p));privateMode=p!=0;return url;}
    public const int LaunchIgnore=0,LaunchFocus=1,LaunchRegularTab=2,LaunchPrivateWindow=3,LaunchRefusePrivate=4,LaunchDefer=5;
    public static int LaunchAction(bool privateMode,bool hasUrl,bool locked,bool ready)=>px_launch_action(privateMode?1:0,hasUrl?1:0,locked?1:0,ready?1:0);
    public const int HomeAbort=0,HomeReplace=1,HomeReplaceAndShow=2;
    public static int HomeResume(bool exists,bool selected,bool locked)=>px_home_resume(exists?1:0,selected?1:0,locked?1:0);
    // Profile saves stay dirty until written and retry with backoff.
    public static long SaveBackoffMs(int failures)=>(long)px_save_backoff_ms((uint)Math.Max(0,failures));
    public static bool SaveDue(bool dirty,bool locked,int failures,long nowMs,long retryAtMs,long seconds)=>px_save_due(dirty?1:0,locked?1:0,(uint)Math.Max(0,failures),nowMs,retryAtMs,(ulong)Math.Max(0,seconds))!=0;
    // Clear-on-exit cleanup that is still owed. The main profile is the empty name.
    static string Names(IEnumerable<string> names)=>string.Join('\n',(names??Array.Empty<string>()).Where(n=>n!=null&&!Nul(n)&&!n.Contains('\n')).Select(n=>n==""?"\u0001":n));
    public static List<string> CleanupPending(IEnumerable<string> pending,IEnumerable<string> attempted,IEnumerable<string> failed)=>
        (Take(px_cleanup_pending(Names(pending),Names(attempted),Names(failed)))??"").Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(n=>n=="\u0001"?"":n).ToList();
    public static bool ExitCleanup(bool clearExit,bool mainWindow,bool privateWindow)=>px_exit_cleanup(clearExit?1:0,mainWindow?1:0,privateWindow?1:0)!=0;
    public static bool ClosedKeep(DateTime when,DateTime since,DateTime until,bool everything)=>px_closed_keep(when.Ticks,since.Ticks,until.Ticks,everything?1:0)!=0;
    // Folder sync rules.
    public const int SyncGuardOk=0,SyncGuardSelf=1,SyncGuardOther=2;
    public static int SyncGuard(string op,bool selfSyncing,bool otherSyncing)=>Nul(op)?SyncGuardSelf:px_sync_guard(op??"",selfSyncing?1:0,otherSyncing?1:0);
    public const int SyncIdle=0,SyncConflict=1,SyncIncoming=2,SyncPublish=3;
    public static int SyncStep(bool remote,bool changed,bool pending,bool saltOk)=>px_sync_step(remote?1:0,changed?1:0,pending?1:0,saltOk?1:0);
    public static bool SyncRevisionOk(long incoming,long current)=>px_sync_revision_ok(incoming,current)!=0;
    public static long SyncNextRevision(long current){long n=px_sync_next_revision(current);if(n<0)throw new OverflowException();return n;}
    public const int WriteOk=0,WriteRemoteChanged=1,WriteConflictKept=2,WriteBusy=3;
    public static int SyncWriteOutcome(bool lockHeld,bool preMatch,bool replacedMatch)=>px_sync_write_outcome(lockHeld?1:0,preMatch?1:0,replacedMatch?1:0);
    public static bool SyncLockStale(TimeSpan age)=>px_sync_lock_stale((long)age.TotalMilliseconds)!=0;
    public static string SyncConflictName(DateTime utc)=>Take(px_sync_conflict_name(utc.ToString("yyyyMMdd'T'HHmmss'Z'",CultureInfo.InvariantCulture),Guid.NewGuid().ToString("N")[..8]));
    public static bool Valid(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.UserInfo.Length==0;
    public static string Clean(string url)
    {
        if(!Valid(url))return url;
        int q=url.IndexOf('?'),h=url.IndexOf('#');
        if(q<0 || (h>=0 && h<q))return url;
        string tail=h<0?"":url[h..];
        var parts=url[(q+1)..(h<0?url.Length:h)].Split('&');
        var keep=parts.Where(s=>tracking_key(Uri.UnescapeDataString(s.Split('=')[0]))==0).ToArray();
        return keep.Length==parts.Length?url:url[..q]+(keep.Length>0?"?"+string.Join('&',keep):"")+tail;
    }
}
