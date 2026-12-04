using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class Program {
 [STAThread] static int Main(string[] args) {
  if(args.Length==1 && args[0]=="--self-test") return Tap.SelfTest()?0:1;
  ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
  Application.EnableVisualStyles();
  Application.SetCompatibleTextRenderingDefault(false);
  Application.Run(new Receiver());
  return 0;
 }
}
internal static class Tap {
 internal const string Head="(ROCHA CNC - USINAGEM - SPINDLE LIGA)";
 internal const string SafeRevision="(ROCHA CNC Z SEGURO R2)";
 static readonly CultureInfo IC=CultureInfo.InvariantCulture;
 const string N=@"-?[0-9]{1,4}\.[0-9]{4}", XY="X"+N+" Y"+N, Z="Z"+N, F=@" F[0-9]{1,5}\.[0-9]";
 static readonly Regex Move=new Regex("^(?:G0 (?:"+XY+"|"+Z+")|G1 (?:"+XY+"|"+Z+")"+F+"|G[23] "+XY+" I"+N+" J"+N+F+")$",RegexOptions.CultureInvariant);
 static readonly Regex Number=new Regex(@"([XYZF])(-?[\d.]+)",RegexOptions.CultureInvariant);
 static readonly Regex Comment=new Regex(@"^\([^()]*\)$",RegexOptions.CultureInvariant);
 static readonly Regex Lift=new Regex(@"^G0 Z[0-9]{1,3}\.[0-9]{4}$",RegexOptions.CultureInvariant);
 internal static bool Valid(string raw) {
  if(raw==null || raw.Length<250 || raw.Length>500000) return false;
  var lines=raw.Replace("\r\n","\n").Split('\n');
  if(lines.Length>30000 || lines[0]!=Head || !lines.Contains(SafeRevision,StringComparer.Ordinal)) return false;
  var cmd=new List<string>();
  foreach(string l in lines) {
   if(l.Length>200 || l.Any(c=>c<32||c>126)) return false;
   if(l.Length!=0&&!Comment.IsMatch(l)) cmd.Add(l);
  }
  if(cmd.Count<11||cmd[0]!="G21 G17 G90 G94 G40 G80"||cmd[1]!="G91.1"||cmd[2]!="G61"||cmd[3]!="M05"||!Lift.IsMatch(cmd[4])
   ||cmd[5]!="S18000 M03"||cmd[6]!="G04 P7"||cmd[cmd.Count-3]!=cmd[4]||cmd[cmd.Count-2]!="M05"||cmd[cmd.Count-1]!="M30") return false;
  var lift=Double.Parse(cmd[4].Substring(4),IC);
  if(lift<=0||lift>100) return false;
  bool xy=false,atSafe=true,exact=true;
  for(int i=7;i<cmd.Count-3;i++){
   string l=cmd[i];
   if(l=="G61"){exact=true;continue;}
   if(l=="G64"){exact=false;atSafe=false;continue;}
   if(!Move.IsMatch(l))return false;
   if(l.StartsWith("G0 Z",StringComparison.Ordinal)) {if(l!=cmd[4])return false;atSafe=exact;}
   if(l.StartsWith("G0 X",StringComparison.Ordinal)&&(!atSafe||!exact))return false;
   if(l.StartsWith("G1 Z",StringComparison.Ordinal))atSafe=false;
   if(l.Contains(" X"))xy=true;
   foreach(Match m in Number.Matches(l)){
    double v=Double.Parse(m.Groups[2].Value,IC);
    switch(m.Groups[1].Value) {
    case "X":if(v< -900||v>0)return false;break;
    case "Y":if(v<10||v>1310)return false;break;
    case "Z":if(v< -50||v>100)return false;break;
    case "F":if(v<=0||v>30000)return false;break;
    }
   }
  }
  return xy;
 }
 internal static string ForProfile(string raw,bool milliseconds){
  if(!Valid(raw))throw new InvalidDataException("Arquivo de usinagem fora do formato esperado.");
  var lines=raw.Replace("\r\n","\n").Split('\n');
  for(int i=0;i<lines.Length;i++)if(lines[i]=="G04 P7")lines[i]=milliseconds?"G04 P7000":"G04 P7";
  return String.Join("\r\n",lines);
 }
 internal static bool SelfTest(){
  const string sample=Head+"\r\n"+SafeRevision+"\r\n(ZERO NA QUINA INFERIOR DIREITA. PROGRAMA PARA VALIDACAO UNITARIA, NAO EXECUTAR.)\r\n(CENTRO DA FRESA)\r\nG21 G17 G90 G94 G40 G80\r\nG91.1\r\nG61\r\nM05\r\nG0 Z20.3200\r\nS18000 M03\r\nG04 P7\r\nG0 X-800.0000 Y1200.0000\r\nG1 Z-5.0000 F300.0\r\nG1 X-799.0000 Y1200.0000 F900.0\r\nG0 Z20.3200\r\nM05\r\nM30\r\n";
  const string retract="\r\nG0 Z20.3200\r\nM05\r\nM30\r\n";
  const string next="\r\n(PECA 2)\r\nG61\r\nG0 Z20.3200\r\nG0 X-700.0000 Y1200.0000\r\nG1 Z-3.0000 F300.0\r\nG0 Z20.3200\r\n(PECA 3)\r\nG0 X-600.0000 Y1200.0000\r\nG1 Z-3.0000 F300.0";
  var multiple=sample.Replace(retract,next+retract);
  return Valid(multiple)&&!Valid(multiple.Replace("(PECA 2)\r\nG61\r\nG0 Z20.3200","(PECA 2)\r\nG61"))
   &&!Valid(multiple.Replace("(PECA 2)\r\nG61","(PECA 2)\r\nG64"))&&!Valid(sample.Replace(SafeRevision,"(REVISAO ANTERIOR)"))
   &&Valid(sample)&&ForProfile(sample,true).Contains("\r\nG04 P7000\r\n")&&ForProfile(sample,false)==sample
  &&!Valid(sample.Replace("G04 P7","G04 P7000"))&&!Valid(sample.Replace("G1 Z-5.0000 F300.0","M98 P3"))
  &&!Valid(sample.Replace("X-800.0000","X800.0000"))&&!Valid(sample.Replace("G1 X-799.0000 Y1200.0000 F900.0","G0 X-799.0000 Y1200.0000"))
  &&!Valid(sample.Replace("G0 Z20.3200","G0 Z-20.3200"));
 }
}
internal sealed class Job {
 internal Guid Id;
 internal DateTimeOffset Time;
 internal string Code;
 internal bool Fresh {get{return DateTimeOffset.UtcNow-Time < TimeSpan.FromMinutes(10)&&Time <= DateTimeOffset.UtcNow.AddMinutes(1);}}
}
internal sealed class Cloud : IDisposable {
 const string Endpoint="https://etwytmohjfxscivljsph.supabase.co";
 const string Key="sb_publishable_7TCpjm72A96iNt9Je61t5w_S7YJW50n";
 readonly HttpClient http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false }){Timeout=TimeSpan.FromSeconds(12)};
 readonly JavaScriptSerializer js=new JavaScriptSerializer{MaxJsonLength=750000};
 string token,refresh; DateTimeOffset expires;
 internal bool Signed {get{return !String.IsNullOrEmpty(token);}}
 async Task<string> Call(HttpMethod method,string path,object body,bool authed){
  using(var req=new HttpRequestMessage(method,Endpoint+path)){
   req.Headers.Add("apikey",Key);
   if(authed)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
   if(body!=null)req.Content=new StringContent(js.Serialize(body),Encoding.UTF8,"application/json");
   using(var response=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead)){
    if(!response.IsSuccessStatusCode)throw new IOException("Conta ou rede indisponivel (HTTP "+(int)response.StatusCode+").");
    if(response.Content.Headers.ContentLength>750000)throw new IOException("Resposta excede o limite.");
    using(var stream=await response.Content.ReadAsStreamAsync())
    using(var mem=new MemoryStream()){
     byte[] b=new byte[8192];int n;
     while((n=await stream.ReadAsync(b,0,b.Length))>0){if(mem.Length+n>750000)throw new IOException("Resposta excede o limite.");mem.Write(b,0,n);}
     return Encoding.UTF8.GetString(mem.ToArray());
    }
   }
  }
 }
 void Session(string json){
  var x=js.Deserialize<Dictionary<string,object>>(json);
  token=(string)x["access_token"];refresh=(string)x["refresh_token"];
  expires=DateTimeOffset.UtcNow.AddSeconds(Convert.ToInt32(x["expires_in"]));
 }
 internal async Task Login(string email,string password){
  Session(await Call(HttpMethod.Post,"/auth/v1/token?grant_type=password",new {email=email,password=password},false));
 }
 async Task Renew(){
  if(DateTimeOffset.UtcNow.AddMinutes(1)>=expires)Session(await Call(HttpMethod.Post,"/auth/v1/token?grant_type=refresh_token",new {refresh_token=refresh},false));
 }
 internal async Task<Job> Read(){
  await Renew();
  string after=Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(-10).ToString("o"));
  var data=await Call(HttpMethod.Get,"/rest/v1/rocha_cnc_transfer?select=job_id,sent_at,tap&sent_at=gt."+after+"&limit=1",null,true);
  var a=js.Deserialize<List<Dictionary<string,object>>>(data);
  if(a.Count==0)return null;
  var j=new Job {Id=Guid.Parse((string)a[0]["job_id"]),Time=DateTimeOffset.Parse((string)a[0]["sent_at"],CultureInfo.InvariantCulture),Code=(string)a[0]["tap"]};
  return j.Fresh&&Tap.Valid(j.Code)?j:null;
 }
 internal async Task Remove(Guid id){
  await Renew();await Call(HttpMethod.Delete,"/rest/v1/rocha_cnc_transfer?job_id=eq."+id.ToString("D"),null,true);
 }
 public void Dispose(){http.Dispose();}
}
internal static class Mach {
 static bool Flag(dynamic sc,int n){return Convert.ToBoolean((object)sc.GetOEMLED(n));}
 static bool Idle(dynamic sc){
  return !Convert.ToBoolean((object)sc.IsMoving()) && !Convert.ToBoolean((object)sc.IsLoading())
  && Flag(sc,800)&&Flag(sc,803)&&!Flag(sc,804)&&!Flag(sc,805)&&!Flag(sc,806)&&!Flag(sc,813)&&!Flag(sc,11);
 }
 internal static async Task Load(Job j,bool milliseconds){
  if(!j.Fresh)throw new IOException("Envio expirado. Envie outra vez do celular.");
  var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Rocha CNC - Programas");
  Directory.CreateDirectory(path);
  var file=Path.Combine(path,"Rocha-CNC-"+j.Id.ToString("D")+".tap");
  var body=Tap.ForProfile(j.Code,milliseconds);
  try{
   dynamic doc=Marshal.GetActiveObject("Mach4.Document");
   dynamic sc=doc.GetScriptDispatch();
   if(!Idle(sc))throw new InvalidOperationException("Mach3 precisa estar em RESET, ocioso, com o spindle parado.");
   if(File.Exists(file)){
    if(!String.Equals(File.ReadAllText(file,Encoding.ASCII),body,StringComparison.Ordinal))throw new IOException("Arquivo local diferente do envio. Nao foi carregado.");
   }else{
    using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
    using(var w=new StreamWriter(f,Encoding.ASCII))w.Write(body);
   }
   if(!Idle(sc))throw new InvalidOperationException("Estado do Mach3 mudou; nada foi carregado.");
   sc.LoadFile(file);
   for(int i=0;i<24;i++){
    await Task.Delay(250);
    var name=Convert.ToString((object)sc.FileName());
    if(String.Equals(Path.GetFileName(name),Path.GetFileName(file),StringComparison.OrdinalIgnoreCase))return;
   }
   throw new InvalidOperationException("Mach3 nao confirmou a abertura. Confira a tela antes de reenviar.");
  }catch(COMException){throw new InvalidOperationException("Nao consegui falar com o Mach3 aberto.");}
 }
}
internal sealed class Receiver : Form {
 readonly Cloud cloud=new Cloud();
 readonly TextBox email=new TextBox{Width=440,AccessibleName="E-mail"};
 readonly TextBox pass=new TextBox{Width=440,UseSystemPasswordChar=true,AccessibleName="Senha"};
 readonly ComboBox dwell=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=440};
 readonly Button login=new Button{Text="Entrar na conta Rocha CNC",AutoSize=true};
 readonly Button confirm=new Button{Text="Confirmar e carregar no Mach3",AutoSize=true,Enabled=false};
 readonly Label status=new Label{AutoSize=true,MaximumSize=new Size(440,0)};
 readonly Timer timer=new Timer{Interval=3000};
 Job job;Guid loaded;bool busy;
 internal Receiver(){
  Text="Rocha CNC | Receber no Mach3";Width=495;Height=330;
  var p=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
  p.Controls.Add(new Label{Text="E-mail da conta Rocha CNC",AutoSize=true});p.Controls.Add(email);
  p.Controls.Add(new Label{Text="Senha da conta Rocha CNC",AutoSize=true});p.Controls.Add(pass);p.Controls.Add(login);
  p.Controls.Add(new Label{Text="Mach3 – G04 Dwell param in Milliseconds",AutoSize=true});
  dwell.Items.AddRange(new object[]{"Ainda nao conferi","Desmarcada (segundos)","Marcada (milissegundos)"});dwell.SelectedIndex=0;
  p.Controls.Add(dwell);p.Controls.Add(confirm);p.Controls.Add(status);Controls.Add(p);
  status.Text="Entre uma vez e deixe esta janela aberta.";
  dwell.SelectedIndexChanged+=(s,e)=>Sync();
  login.Click+=async(s,e)=>{if(busy)return;busy=true;login.Enabled=false;
   try{await cloud.Login(email.Text.Trim(),pass.Text);pass.Clear();pass.Enabled=false;email.Enabled=false;status.Text="Aguardando envio do celular.";timer.Start();}
   catch(Exception ex){pass.Clear();status.Text=ex.Message;login.Enabled=true;}
   finally{busy=false;Sync();}
   if(cloud.Signed)await Poll();
  };
  confirm.Click+=async(s,e)=>{
   if(busy||job==null||!job.Fresh||dwell.SelectedIndex<1)return;
   var target=job;busy=true;Sync();
   try{
    await Mach.Load(target,dwell.SelectedIndex==2);
    loaded=target.Id;job=null;status.Text="Carregado no Mach3. Nenhum ciclo foi iniciado.";
    try{await cloud.Remove(target.Id);}catch{}
   }catch(Exception ex){status.Text=ex.Message;}
   finally{busy=false;Sync();}
  };
  timer.Tick+=async(s,e)=>await Poll();
  FormClosed+=(s,e)=>{timer.Stop();cloud.Dispose();};
 }
 void Sync(){confirm.Enabled=!busy&&job!=null&&job.Fresh&&dwell.SelectedIndex>0;}
 async Task Poll(){
  if(busy||!cloud.Signed)return;
  busy=true;
  try{
   var j=await cloud.Read();
   if(j!=null&&j.Id!=loaded&&(job==null||j.Id!=job.Id)){
    job=j;status.Text="Arquivo de "+j.Time.ToLocalTime().ToString("HH:mm:ss")+" pronto. Confirme so para carregar.";
   }else if(j==null){job=null;if(loaded==Guid.Empty)status.Text="Aguardando envio do celular.";}
  }catch(Exception ex){job=null;status.Text=ex.Message;}
  finally{busy=false;Sync();}
 }
}
