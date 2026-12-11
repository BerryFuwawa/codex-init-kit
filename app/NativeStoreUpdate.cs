using System;
using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;

namespace CodexKit {
internal static class NativeStoreUpdate {
    const string Channel="Microsoft-Windows-Store/Operational";
    const string Product="9PLM9XGG6VKS";

    internal static bool? TransitionPending(string message,Version installed){
        if(String.IsNullOrEmpty(message)||!message.Contains("StateTransition ::")||
            !Regex.IsMatch(message,@"\bProductId\s*=\s*"+Product+@"\b"))return null;
        var state=Regex.Match(message,@"\bNewState\s*=\s*(?<state>[A-Za-z]+)");
        if(!state.Success)return null;
        var target=Regex.Match(message,@"OpenAI\.Codex_(?<version>[0-9.]+)_x64__2p2nqsd0c76g0");
        Version version;
        if(target.Success&&Version.TryParse(target.Groups["version"].Value,out version)&&version<=installed)return false;
        var name=state.Groups["state"].Value;
        return name=="Working"||name=="Pending"||name=="BlockedOnUser";
    }

    internal static bool IsPending(Version installed){
        // Store staging can make VerifyIsOK false before WinRT exposes a deployment flag.
        var query=new EventLogQuery(Channel,PathType.LogName,"*[System[EventID=2006 and TimeCreated[timediff(@SystemTime) <= 86400000]]]"){ReverseDirection=true};
        try{
            using(var reader=new EventLogReader(query)){
                EventRecord record;
                while((record=reader.ReadEvent())!=null){
                    using(record){
                        var properties=record.Properties;
                        var pending=TransitionPending(properties.Count==0?null:properties[0].Value as string,installed);
                        if(pending.HasValue)return pending.Value;
                    }
                }
            }
        }catch(EventLogException){return false;}
        catch(UnauthorizedAccessException){return false;}
        catch(System.Security.SecurityException){return false;}
        return false;
    }
}
}
