using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Hubu {
// Framework HttpClientHandler cannot select an outgoing interface per connection.
// This transport is exclusively for the fixed, plain HTTP campus endpoint.
// No proxy, DNS lookup, connection pool, implicit redirects or automatic retries.
internal sealed class CampusHttp:HttpMessageHandler {
    const int MaxBody=65536,MaxHeaders=16384;
    const SocketOptionName UnicastInterface=(SocketOptionName)31; // IP_UNICAST_IF
    static readonly Uri Origin=new Uri(Portal.Root);
    static readonly IPEndPoint Server=new IPEndPoint(IPAddress.Parse(Origin.Host),Origin.Port);
    readonly CookieContainer cookies=new CookieContainer(12,12,4096);
    readonly Link link;
    readonly Func<bool> current;
    internal CampusHttp(Link link,Func<bool> current){
        this.link=link;this.current=current;
    }
#if TEST
    internal int LoopbackPort;
#endif
    static void Require(bool value){if(!value)throw new InvalidDataException();}
    internal static void Bind(Socket socket,int index,IPAddress local){
        Require(index>0 && index<=0xffffff && local.AddressFamily==AddressFamily.InterNetwork);
        socket.SetSocketOption(SocketOptionLevel.IP,UnicastInterface,IPAddress.HostToNetworkOrder(index));
        socket.Bind(new IPEndPoint(local,0));
        // Winsock sets IP_UNICAST_IF in network byte order but returns it in host order.
        Require((int)socket.GetSocketOption(SocketOptionLevel.IP,UnicastInterface)==index);
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
        Require(request.RequestUri.GetLeftPart(UriPartial.Authority)==Portal.Root &&
                request.RequestUri.UserInfo=="" && request.RequestUri.Fragment=="" &&
                (request.Method==HttpMethod.Get || request.Method==HttpMethod.Post));
        var body=request.Content==null?null:await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
        try{
            return await Task.Run(()=>{
                ct.ThrowIfCancellationRequested();
                Require(link.CanProbe && current());
                var address=IPAddress.Parse(link.Ip);
                int index=link.Index;
                var server=Server;
#if TEST
                if(LoopbackPort>0){
                    address=IPAddress.Loopback;
                    index=System.Net.NetworkInformation.NetworkInterface.LoopbackInterfaceIndex;
                    server=new IPEndPoint(address,LoopbackPort);
                }
#endif
                using(var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp))
                using(ct.Register(socket.Dispose)){
                    socket.ReceiveTimeout=socket.SendTimeout=7000;
                    Bind(socket,index,address);
                    ct.ThrowIfCancellationRequested();
                    socket.Connect(server);
                    Require(server.Equals(socket.RemoteEndPoint) && address.Equals(((IPEndPoint)socket.LocalEndPoint).Address));
                    using(var stream=new NetworkStream(socket)){
                        // Recheck after TCP setup and immediately before writing any HTTP bytes.
                        Require(current());
                        ct.ThrowIfCancellationRequested();
                        Write(stream,request,body,ct);
                        using(var input=new BufferedStream(stream,4096))return Read(input,cookies,ct);
                    }
                }
            },ct).ConfigureAwait(false);
        }finally{if(body!=null)Array.Clear(body,0,body.Length);}
    }
    void Write(Stream stream,HttpRequestMessage request,byte[] body,CancellationToken ct){
        var text=new StringBuilder().Append(request.Method.Method).Append(' ').Append(request.RequestUri.PathAndQuery)
            .Append(" HTTP/1.1\r\nHost: ").Append(Origin.Host).Append("\r\nConnection: close\r\n");
        void Header(string name,string value){
            foreach(char c in value)Require(c>=32 && c<=126);
            text.Append(name).Append(": ").Append(value).Append("\r\n");
        }
        foreach(var h in request.Headers){
            switch(h.Key.ToLowerInvariant()){
                case "user-agent":case "referer":case "x-requested-with":case "x-kl-kfa-ajax-request":
                case "x-csrf-token":case "origin":Header(h.Key,string.Join(" ",h.Value));break;
                default:throw new InvalidDataException();
            }
        }
        var cookie=cookies.GetCookieHeader(request.RequestUri);
        if(cookie!="")Header("Cookie",cookie);
        if(body!=null){
            Require(body.Length<=MaxBody);
            Header("Content-Type","application/x-www-form-urlencoded; charset=UTF-8");
            Header("Content-Length",body.Length.ToString(CultureInfo.InvariantCulture));
        }
        Require(text.Length<MaxHeaders);
        var headers=Encoding.ASCII.GetBytes(text.Append("\r\n").ToString());
        ct.ThrowIfCancellationRequested();
        stream.Write(headers,0,headers.Length);
        if(body!=null){
            Require(current());
            ct.ThrowIfCancellationRequested();stream.Write(body,0,body.Length);
        }
    }
    // Accept bounded HTTP/1.0 or HTTP/1.1 replies with a single framing mode.
    // Only the redirect, MIME type and per-session cookies are consumed.
    internal static HttpResponseMessage Read(Stream input,CookieContainer jar,CancellationToken ct){
        int remaining=MaxHeaders;
        string Line(){
            var s=new StringBuilder();
            while(--remaining>=0){
                int c=input.ReadByte();
                if(c==13){Require(input.ReadByte()==10);return s.ToString();}
                Require(c==9 || c>=32 && c<=255);
                s.Append((char)c);
            }
            throw new InvalidDataException();
        }
        var parts=Line().Split(' ');
        Require(parts.Length>=2 && (parts[0]=="HTTP/1.0" || parts[0]=="HTTP/1.1") && parts[1].Length==3);
        var code=int.Parse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture);
        Require(code==200 || code==301 || code==302 || code==303 || code==307 || code==308);
        string type=null,location=null;
        int? length=null;
        bool chunked=false;
        for(;;){
            string line=Line();
            if(line.Length==0)break;
            int sep=line.IndexOf(':');
            Require(sep>0);
            string key=line.Substring(0,sep).ToLowerInvariant(),value=line.Substring(sep+1).Trim();
            switch(key){
                case "content-length":
                    Require(length==null && !chunked);
                    length=int.Parse(value,NumberStyles.None,CultureInfo.InvariantCulture);
                    Require(length<=MaxBody);break;
                case "transfer-encoding":
                    Require(!chunked && length==null && value.Equals("chunked",StringComparison.OrdinalIgnoreCase));
                    chunked=true;break;
                case "content-encoding":Require(value=="identity");break;
                case "location":Require(location==null);location=value;break;
                case "content-type":Require(type==null);type=value;break;
                case "set-cookie":jar.SetCookies(Origin,value);break;
            }
        }
        if(code!=200){
            Require(!string.IsNullOrEmpty(location));
            var redirect=new HttpResponseMessage((HttpStatusCode)code);
            redirect.Headers.Location=new Uri(location,UriKind.RelativeOrAbsolute);
            return redirect;
        }
        Require(location==null && type!=null);
        using(var body=new MemoryStream()){
            var buffer=new byte[4096];
            void Copy(int count,bool untilClose){
                while(count>0){
                    ct.ThrowIfCancellationRequested();
                    int n=input.Read(buffer,0,Math.Min(count,buffer.Length));
                    if(n==0){Require(untilClose);return;}
                    Require(body.Length+n<=MaxBody);
                    body.Write(buffer,0,n);
                    count-=n;
                }
            }
            if(chunked){
                for(;;){
                    int n=int.Parse(Line().Split(';')[0],NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);
                    Require(n>=0 && n<=MaxBody-body.Length);
                    if(n==0){Require(Line()=="");break;}
                    Copy(n,false);
                    Require(Line()=="");
                }
            }else Copy(length??(MaxBody+1),!length.HasValue);
            var response=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(body.ToArray())};
            response.Content.Headers.ContentType=System.Net.Http.Headers.MediaTypeHeaderValue.Parse(type);
            return response;
        }
    }
}
}
