import { isAct, Sketch } from "./Sketch";
import React from "react";
import { AbsoluteFill, interpolate, spring } from "remotion";
import { body, display } from "../common";
import { Word } from "../types";
import { Hantelek } from "./Hantelek";

const clean = (s: string) => s.toLocaleLowerCase("pl").replace(/[^\p{L}\p{N}]/gu, "");
// Anchor the payoff to the actual voice, keeping time to read the result.
export function storyBeat(words: Word[], cue: unknown, frames: number, fps: number) {
  const key = typeof cue === "string" ? clean(cue) : "";
  const word = key && words.find(w => clean(w.text) === key);
  const target = word ? word.startMs * fps / 1000 : frames * .52;
  return Math.max(0, Math.round(Math.max(frames * .16, Math.min(target, frames * .72))));
}

const palettes = {
  calendar: { label: "REZERWACJE", caption: "Czwartek", result: "Ola • 18:00" },
  pass: { label: "PAKIETY", caption: "Pakiet Marty", result: "Zostały 2 wejścia" },
  strength: { label: "POSTĘPY", caption: "Przysiad", result: "Nowy rekord!" }
};
type Props = { mode: unknown; f: number; fps: number; beat: number; talk: number };

export const Story: React.FC<Props> = ({mode,f,fps,beat,talk}) => {
  if (isAct(mode)) return <Sketch {...{mode, f, fps, beat, talk}}/>;
  const kind = mode === "pass" || mode === "strength" ? mode : "calendar";
  const {label, caption, result} = palettes[kind];
  const landed = f >= beat;
  const hit = spring({fps,frame:f-beat,config:{damping:13,stiffness:175}});
  const t = (offset: number) => interpolate(f,[offset,offset+9],[0,1],{extrapolateLeft:"clamp",extrapolateRight:"clamp"});
  const mint = "#65f5c5";
  const violet = "#6933d5";
  const ink = "#211739";
  const glow = kind==="calendar"?"#6651da":kind==="pass"?"#227e83":"#994174";
  return <AbsoluteFill style={{fontFamily:display,alignItems:"center",color:"white"}}>
    <div style={{position:"absolute",inset:-140,background:`radial-gradient(ellipse at 50% 40%, ${glow}, #151334 56%, #09091c 90%)`}}>
      {[0,1,2,3,4].map(i=><div key={i} style={{position:"absolute",left:"50%",top:716,
        width:720+i*350,height:720+i*350,borderRadius:"50%",border:"4px solid #ffffff14",
        transform:`translate(-50%, -50%) scale(${1+.05*Math.sin(f/20-i)+.06*hit})`}}/>)}
    </div>
    <div style={{position:"absolute",top:206,fontSize:43,letterSpacing:8,fontWeight:700,color:mint}}>HANTLY / {label}</div>
    <div style={{position:"absolute",top:252,transform:"translateY("+(-26*hit+7*Math.sin(f/9))+"px) rotate("+(-5+10*hit)+"deg)"}}>
      <Hantelek id="story-host" size={572} mood={landed?"celebrate":"think"} frame={f} talk={talk}/>
    </div>
    <div style={{position:"absolute",top:766,width:906,padding:"36px 44px",boxSizing:"border-box",borderRadius:52,
      background:"#fcfbff",color:ink,boxShadow:"0 26px 56px #0e052c66",transform:"scale("+(.98+.02*t(0)+.025*Math.sin(hit*Math.PI))+")"}}>
      <div style={{display:"flex",alignItems:"center",justifyContent:"space-between",fontSize:48,fontWeight:800}}>
        {caption}<span style={{fontSize:32,color:violet}}>{kind==="calendar"?"60 min":kind==="pass"?(landed?"6 / 8":"5 / 8"):"kg"}</span>
      </div>
      <div style={{height:182,display:"flex",alignItems:"center",justifyContent:"space-between",gap:12}}>
        {kind==="calendar" ? ["16:00","17:00","18:00"].map((h,i)=>
          <div key={h} style={{flex:1,borderRadius:26,fontSize:47,fontWeight:700,textAlign:"center",padding:"25px 0",
            background:i===2&&landed?violet:"#eee9fb",color:i===2&&landed?"white":ink,
            transform:"scale("+(i===2?1+.08*Math.sin(hit*Math.PI):1)+")"}}>{h}</div>)
        : kind==="pass" ? Array.from({length:8},(_,i)=>
          <div key={i} style={{width:80,height:80,borderRadius:40,display:"grid",placeItems:"center",fontSize:43,fontWeight:800,
            color:"white",background:i<5||i===5&&landed?violet:"#e9e5f5",transform:"scale("+(i===5?1+.24*Math.sin(hit*Math.PI):1)+")"}}>{i<5||i===5&&landed?"✓":""}</div>)
        : [40,45,50,55].map((kg,i)=>
          <div key={kg} style={{flex:1,alignSelf:"flex-end",marginBottom:15,textAlign:"center",borderRadius:18,
            height:(68+i*24)*(i===3?hit:t(i*3)),background:i===3?violet:"#e6defe",color:i===3?"white":ink,
            fontWeight:800,fontSize:38,overflow:"hidden",lineHeight:"62px"}}>{kg}</div>)}
      </div>
      <div style={{fontSize:40,display:"flex",justifyContent:"center",alignItems:"center",gap:14,height:93,borderRadius:28,
        fontFamily:body,fontWeight:800,background:landed?"#c9faeb":"#eeeafa",color:landed?"#115643":ink}}>
        {landed?"✓  "+result:kind==="calendar"?"Wybierz godzinę":kind==="pass"?"Trening w toku":"Ostatnio 50 kg"}
      </div>
    </div>
    {landed && Array.from({length:14},(_,i)=>{
      const u=t(beat+i%3), a=i*2.4;
      return <div key={i} style={{position:"absolute",left:530+Math.cos(a)*(220+u*195),top:532+Math.sin(a)*(100+u*110)+u*u*50,
        width:18,height:29,borderRadius:6,background:[mint,"#ffca65","#e89dff"][i%3],opacity:1-u,transform:"rotate("+(i*31+u*160)+"deg)"}}/>;
    })}
  </AbsoluteFill>;
};
