using Microsoft.VisualBasic.FileIO;

sealed class PasswordImport
{
    public List<Login> Added {get;}=new();
    public int Existing {get;private set;}
    public int Invalid {get;private set;}

    public static PasswordImport Read(string path,List<Login> saved)
    {
        using var file=File.OpenRead(path);
        if(file.Length>8*1024*1024)throw new InvalidDataException("Choose a password file under 8 MB.");
        using var reader=new StreamReader(file,new UTF8Encoding(false,true),true);
        try{return Parse(reader.ReadToEnd(),saved);}
        catch(DecoderFallbackException){throw new InvalidDataException("Save the file as UTF-8 and try again.");}
    }

    public static PasswordImport Parse(string text,List<Login> saved)
    {
        var result=new PasswordImport();
        var known=saved.Select(x=>(x.Site,x.User)).ToHashSet();
        using var input=new StringReader(text);
        string first;
        do first=input.ReadLine();while(first!=null && string.IsNullOrWhiteSpace(first));
        if(first==null)throw new InvalidDataException("This file is empty.");
        int separator=first.IndexOfAny(new[]{'\t','|',',',';'});
        if(separator<0)throw new InvalidDataException("Each row needs a website, username and password. Separate them with tabs, commas or |.");
        char delimiter=first[separator];
        bool plain=delimiter is '|' or '\t';
        using var parser=new TextFieldParser(new StringReader(text)){
            TrimWhiteSpace=false,HasFieldsEnclosedInQuotes=!plain
        };
        parser.SetDelimiters(delimiter.ToString());
        int site=0,user=1,password=2,width=3;
        bool start=true;
        while(!parser.EndOfData){
            string[] row;
            try{row=parser.ReadFields();}
            catch(MalformedLineException){throw new InvalidDataException("Invalid quoting in the password file. Check the CSV and try again.");}
            if(row==null)break;
            if(start){
                start=false;
                string[] headers=row.Select(s=>s.Trim().ToLowerInvariant()).ToArray();
                // Chrome, Edge, Firefox, Safari/iPhone, Bitwarden, LastPass, 1Password and Dashlane exports.
                // Header names are recognized in project_x_core: 1 = website, 2 = username, 3 = password.
                int url=Array.FindIndex(headers,x=>Native.CsvHeader(x)==1);
                int account=Array.FindIndex(headers,x=>Native.CsvHeader(x)==2);
                int secret=Array.FindIndex(headers,x=>Native.CsvHeader(x)==3);
                if(url>=0 && account>=0 && secret>=0){
                    (site,user,password,width)=(url,account,secret,row.Length);
                    continue;
                }
            }
            if(row.Length!=width){result.Invalid++;continue;}
            string address=row[site].Trim(),name=row[user].Trim(),value=row[password];
            if(!address.Contains("://"))address="https://"+address;
            // Older exports keep http:// addresses. Project-X only fills over HTTPS, so store the HTTPS origin.
            if(address.StartsWith("http://",StringComparison.OrdinalIgnoreCase)&&Uri.TryCreate(address,UriKind.Absolute,out var insecure)&&insecure.UserInfo.Length==0)
                address=new UriBuilder(insecure){Scheme=Uri.UriSchemeHttps,Port=insecure.IsDefaultPort?-1:insecure.Port}.Uri.AbsoluteUri;
            if(!address.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ||
               address.Contains('\\') || address.Any(char.IsControl) ||
               !Uri.TryCreate(address,UriKind.Absolute,out var uri) || uri.UserInfo.Length!=0 ||
               uri.HostNameType==UriHostNameType.Unknown ||
               (!uri.Host.Contains('.') && !uri.IsLoopback && uri.HostNameType!=UriHostNameType.IPv6) ||
               name.Length==0 || name.Any(char.IsControl) || value.Length==0 || value.Contains('\0')){
                result.Invalid++;continue;
            }
            string origin=new UriBuilder(uri){Host=uri.IdnHost}.Uri.GetLeftPart(UriPartial.Authority);
            if(!known.Add((origin,name))){result.Existing++;continue;}
            result.Added.Add(new(origin,name,value));
        }
        return result;
    }
}

sealed partial class Browser
{
    void ImportPasswords()
    {
        using var picker=new OpenFileDialog{
            Title="Import passwords",Filter="Password files (*.csv, *.txt, *.tsv)|*.csv;*.txt;*.tsv",
            AddToRecent=false,RestoreDirectory=true
        };
        var original=vault.Items;
        bool Ready()=>!Locked && vault.Open && !IsPrivate(current) && ReferenceEquals(original,vault.Items);
        if(picker.ShowDialog(this)!=DialogResult.OK || !Ready())return;
        var batch=PasswordImport.Read(picker.FileName,original);
        string summary=$"{batch.Added.Count} new logins, {batch.Existing} duplicates and {batch.Invalid} invalid rows.";
        if(batch.Added.Count==0){Log(summary+" No changes made.");return;}
        if(!Confirm(summary+"\n\nImport new logins into this vault? Existing passwords will stay unchanged. Notes and verification codes are excluded.") || !Ready())return;
        vault.Commit(original.Concat(batch.Added).ToList());
        Log($"Imported {batch.Added.Count} logins. The original file still contains readable passwords.");
    }
}
