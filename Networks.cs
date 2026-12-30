using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Connectivity=Windows.Networking.Connectivity;

namespace Hubu {
// A connection snapshot includes the address and interface index. A remembered
// network deliberately excludes both: DHCP leases and interface indices change.
internal sealed class Link {
    internal readonly Guid Adapter;
    internal readonly int Index;
    internal readonly string Ip,Mac,Gateway,GatewayMac,Ssid,Key,LegacyKey;
    internal readonly bool Wifi,Physical;
    internal string Type=>Wifi?"Wi-Fi":"以太网";
    internal string Label=>Wifi?(CampusWifi?Ssid:"Wi-Fi"):"有线网络";
    internal bool CampusWifi=>Wifi && (Ssid=="HUBU-STUDENT" || Ssid=="HUBU-WLAN");
    internal bool CanProbe=>Key!=null && (!Wifi || CampusWifi);

    internal Link(Guid adapter,int index,bool physical,bool wifi,string ssid,string ip,
                  string mac,string gateway,string gatewayMac,string security=""){
        Adapter=adapter;Index=index;Physical=physical;Wifi=wifi;Ssid=wifi?ssid:null;
        Ip=ip;Mac=NormalizeMac(mac);Gateway=gateway;GatewayMac=NormalizeMac(gatewayMac);
        if(!physical || index<=0 || index>0xffffff || adapter==Guid.Empty ||
           (wifi && !CampusWifi) || Mac==null || GatewayMac==null ||
           !Usable(ip) || !Usable(gateway) || gateway==ip)return;
        LegacyKey=Fingerprint(adapter.ToString("N"),gateway,GatewayMac);
        Key=Fingerprint("v2",LegacyKey,wifi?ssid:"ethernet",wifi?security:"");
    }
    internal static bool Usable(string value){
        if(!IPAddress.TryParse(value,out var ip) || ip.AddressFamily!=AddressFamily.InterNetwork ||
           ip.ToString()!=value)return false;
        var b=ip.GetAddressBytes();
        return b[0]>0 && b[0]<224 && b[0]!=127 && !(b[0]==169 && b[1]==254);
    }
    internal static string NormalizeMac(string value){
        if(string.IsNullOrEmpty(value))return null;
        if(value.Length==17){
            var delimiter=value[2];
            if((delimiter!='-' && delimiter!=':') || value.Split(delimiter).Any(s=>s.Length!=2))return null;
        }else if(value.Length!=12)return null;
        string h=value.Replace("-","").Replace(":","").ToUpperInvariant();
        return h.Length==12 && h.All(Uri.IsHexDigit) && h!="000000000000" &&
            (Convert.ToByte(h.Substring(0,2),16)&1)==0?h:null;
    }
    static string Fingerprint(params string[] parts){
        using(var algorithm=SHA256.Create()){
            var bytes=Encoding.UTF8.GetBytes(string.Join("|",parts));
            return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-","");
        }
    }
    internal static string Legacy(string old){
        var parts=old?.Split('|');
        if(parts==null || parts.Length!=3 || !Guid.TryParse(parts[0],out var nic) || nic==Guid.Empty ||
           !Usable(parts[1]))return null;
        string mac=NormalizeMac(parts[2]);
        return mac==null?null:Fingerprint(nic.ToString("N"),parts[1],mac);
    }
    internal static bool Same(Link a,Link b)=>a!=null && b!=null && a.CanProbe && b.CanProbe &&
        a.Key==b.Key && a.Index==b.Index && a.Ip==b.Ip && a.Mac==b.Mac;
    internal static Link Select(IEnumerable<Link> links,Options settings){
        return links.Where(n=>n.Physical)
            .OrderBy(n=>settings.IsTrusted(n)?(n.Wifi?1:0):
                n.CanProbe?(n.Wifi?2:3):!n.Wifi || n.CampusWifi?4:string.IsNullOrEmpty(n.Ssid)?5:6)
            .ThenBy(n=>n.Index).FirstOrDefault();
    }
    internal static List<Link> Candidates()=>WindowsLinks.Read();
}

internal sealed class KnownNetwork {
    public string Id {get;set;}
    public string Kind {get;set;}
    public string Name {get;set;}
    internal bool Pending=>Kind=="legacy";
    internal string Display=>string.IsNullOrWhiteSpace(Name)?(Pending?"旧版网络":Kind):Name;
    internal bool Valid=>Id!=null && Id.Length==64 && Id.All(Uri.IsHexDigit) &&
        (Kind=="有线网络" || Kind=="HUBU-STUDENT" || Kind=="HUBU-WLAN" || Pending);
    internal bool Matches(Link link)=>link!=null && link.CanProbe &&
        (Pending?link.LegacyKey==Id:link.Key==Id && link.Label==Kind);
}

internal static class WindowsLinks {
    // Windows SDK netioapi.h, x64. Only the fields consumed here are projected.
    [StructLayout(LayoutKind.Explicit,Size=1352)]
    struct InterfaceRow {
        [FieldOffset(8)] internal int Index;
        [FieldOffset(12)] internal Guid Adapter;
        [FieldOffset(1128)] internal int Type;
        [FieldOffset(1132)] internal int Tunnel;
        [FieldOffset(1152)] internal byte Flags;
        [FieldOffset(1156)] internal int Status;
        [FieldOffset(1164)] internal int MediaState;
    }
    [StructLayout(LayoutKind.Explicit,Size=88)]
    struct Neighbor {
        [FieldOffset(0)] internal ushort Family;
        [FieldOffset(4)] internal uint Address;
        [FieldOffset(28)] internal int Index;
        [FieldOffset(40)] internal ulong Mac;
        [FieldOffset(72)] internal uint Length;
        [FieldOffset(76)] internal uint State;
        [FieldOffset(80)] internal byte Flags;
    }
    [DllImport("iphlpapi.dll")] static extern int GetIfEntry2(ref InterfaceRow row);
    [DllImport("iphlpapi.dll")] static extern int GetIpNetEntry2(ref Neighbor row);

    static bool Hardware(Guid id,int index,NetworkInterfaceType type){
        var row=new InterfaceRow{Index=index};
        // Require physical hardware, not a filter, tunnel or endpoint interface.
        return GetIfEntry2(ref row)==0 && row.Adapter==id && row.Type==(int)type &&
            row.Tunnel==0 && (row.Flags&0x83)==1 && row.Status==1 && row.MediaState==1;
    }
    static string NeighborMac(int index,IPAddress gateway){
        if(gateway==null)return null;
        var row=new Neighbor{Index=index,Family=(ushort)AddressFamily.InterNetwork,
                             Address=BitConverter.ToUInt32(gateway.GetAddressBytes(),0)};
        if(GetIpNetEntry2(ref row)!=0 || row.Index!=index || row.Length!=6 ||
           row.State<2 || row.State>6 || (row.Flags&2)!=0)return null;
        return BitConverter.ToString(BitConverter.GetBytes(row.Mac),0,6);
    }

    // Read the connected SSID for this adapter. Never substitute a profile
    // label, consult a list of nearby access points or request location access.
    static string ConnectedSsid(Guid id,out string security){
        security="";
        try{
            string result=null;
            foreach(var profile in Connectivity.NetworkInformation.GetConnectionProfiles()){
                if(!profile.IsWlanConnectionProfile || profile.NetworkAdapter?.NetworkAdapterId!=id ||
                   profile.GetNetworkConnectivityLevel()==Connectivity.NetworkConnectivityLevel.None)continue;
                if(result!=null)return null;
                result=profile.WlanConnectionProfileDetails?.GetConnectedSsid();
                if(string.IsNullOrEmpty(result))return null;
                var mode=profile.NetworkSecuritySettings;
                security=mode.NetworkAuthenticationType+"/"+mode.NetworkEncryptionType;
            }
            return result;
        }catch{return null;}
    }
    internal static void Watch(Connectivity.NetworkStatusChangedEventHandler changed,bool enable){
        try{
            if(enable)Connectivity.NetworkInformation.NetworkStatusChanged+=changed;
            else Connectivity.NetworkInformation.NetworkStatusChanged-=changed;
        }catch{} // IP change notifications and the local fallback remain available.
    }
    internal static List<Link> Read(){
        var links=new List<Link>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
            bool wifi=nic.NetworkInterfaceType==NetworkInterfaceType.Wireless80211;
            if(nic.OperationalStatus!=OperationalStatus.Up || (!wifi &&
               nic.NetworkInterfaceType!=NetworkInterfaceType.Ethernet &&
               nic.NetworkInterfaceType!=NetworkInterfaceType.GigabitEthernet &&
               nic.NetworkInterfaceType!=NetworkInterfaceType.FastEthernetT &&
               nic.NetworkInterfaceType!=NetworkInterfaceType.FastEthernetFx))continue;
            try{
                var props=nic.GetIPProperties();
                int index=props.GetIPv4Properties().Index;
                if(!Guid.TryParse(nic.Id,out var guid) || !Hardware(guid,index,nic.NetworkInterfaceType))continue;
                string security="";
                string ssid=wifi?ConnectedSsid(guid,out security):null;
                var gateways=props.GatewayAddresses.Select(g=>g.Address).Where(g=>Link.Usable(g.ToString())).Distinct().ToArray();
                var ips=props.UnicastAddresses.Where(u=>u.Address.AddressFamily==AddressFamily.InterNetwork &&
                        u.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred &&
                        Link.Usable(u.Address.ToString())).Select(u=>u.Address.ToString()).Distinct().ToArray();
                // Ambiguous or incomplete IPv4 configuration never grants access.
                var gateway=gateways.Length==1?gateways[0]:null;
                links.Add(new Link(guid,index,true,wifi,ssid,ips.Length==1?ips[0]:null,
                    nic.GetPhysicalAddress().ToString(),gateway?.ToString(),NeighborMac(index,gateway),security));
            }catch(NetworkInformationException){}catch(InvalidOperationException){}catch(NotSupportedException){}
        }
        return links;
    }
}
}
