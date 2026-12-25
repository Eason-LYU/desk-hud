using System;
using DeskHud;
class Tests {
 static int count;
 static void Check(bool x){ if (!x) throw new Exception("case "+count); count++; }
 static void Main(){
  var b=HidBattery.Request(true);
  Check(b.Length==64 && b[1]==0x7c && b[5]==0);
  b=HidBattery.Request(false);
  Check(b[1]==0x7d && b[5]==1);
  b=new byte[]{8,114,0,0,0,7,3,82,0,0};
  Check(HidBattery.Decode(b,10,true)==82);
  Check(HidBattery.Decode(b,10,false)==null);
  Check(HidBattery.Decode(b,7,true)==null);
  b[4]=1; b[7]=0;Check(HidBattery.Decode(b,10,false)==0);
  b[7]=101;Check(HidBattery.Decode(b,10,false)==null);
  b[7]=90;b[2]=255;Check(HidBattery.Decode(b,10,false)==null);
  Check(PingStats.Targets("1.1.1.1")[0]=="223.5.5.5");
  Check(PingStats.Targets("cn").Length==2);
  Check(PingStats.Targets("global").Length==1);
  Check(PingStats.Targets("custom")[0]=="custom");
  Check(HidBattery.Decode(new byte[]{8,114,0,58,0,7,1,100,27,17},10,true)==100);
  b=new byte[]{8,114,0,3,0,7,1,99};
  Check(HidBattery.Decode(b,8,false)==99);
  Check(HidBattery.Decode(b,8,true)==null);
  b[5]=0x23; Check(HidBattery.Decode(b,8,false)==null);
  int n=0;
  Check(PingStats.Select("cn",(h,t)=>{n++;return h=="119.29.29.29" && t ? 23 : -1;})==23 && n==4);
  Check(PingStats.Select("cn",(h,t)=>{n++;return 9;})==9 && n==5);
  Check(PingStats.Source=="TCP 119.29.29.29");
  Check(PingStats.Select("cn",(h,t)=>-1)==-1 && PingStats.Source=="");
  Console.WriteLine(count+" passed");
 }
}