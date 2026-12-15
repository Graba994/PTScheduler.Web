import React from "react";
import { AbsoluteFill, spring } from "remotion";
import { display } from "../common";
import { Hantelek, HantelekMood } from "./Hantelek";

const sets = {
  snooze: ["Nocna zmiana", "Zapisy działają. Ja śpię.", "#302059", "#a9a2ff"],
  lift: ["Dzień ciężarów", "55 kg • nowy rekord!", "#123646", "#5aefc5"],
  send: ["Wolny termin", "Zaproszenie wysłane", "#462353", "#ffba93"]
};
export type Act = keyof typeof sets;
export const isAct = (mode: unknown): mode is Act => mode === "lift" || mode === "snooze" || mode === "send";
const ramp = (n: number) => Math.min(1,Math.max(0,n));
const ease = (n: number) => {const t=ramp(n); return t*t*(3-2*t);};
const move = (x:number,y:number,a=0) => "translate("+x+" "+y+") rotate("+a+")";

const Clock = () => <g stroke="#351f50" strokeWidth="9" strokeLinejoin="round">
  <path d="M-59 70l-22 40M59 70l22 40M0 -90v-30" strokeWidth="20" strokeLinecap="round"/>
  <path d="M-115 -70Q-100 -152 -38 -106ZM115 -70Q100 -152 38 -106Z" fill="#ff976b"/>
  <circle r="100" fill="#ff7566"/><circle r="81" fill="#fff5df"/>
  <path d="M0 -54V0L-29 -38" fill="none" strokeLinecap="round" strokeWidth="12"/>
  <circle r="8" fill="#ff976b"/>
</g>;

const Plane = () => <g strokeLinejoin="round" stroke="#382858" strokeWidth="6">
  <path d="M-113 -63L130 0 -107 65 -67 0Z" fill="white"/>
  <path d="M-67 0L130 0 -86 27Z" fill="#bba7ff"/>
  <path d="M-67 0L-88 27 -110 60Z" fill="#7551da"/>
</g>;

const Bar = () => <g>
  <rect x="-403" y="-15" width="806" height="30" rx="14" fill="#8898be"/>
  <rect x="-400" y="-12" width="800" height="8" rx="4" fill="#fff"/>
  {[-1,1].map(side=><g key={side} transform={"scale("+side+" 1)"}>
    <rect x="270" y="-94" width="65" height="188" rx="18" fill="#ff885d" stroke="#281e47" strokeWidth="9"/>
    <rect x="335" y="-68" width="36" height="136" rx="14" fill="#ffce73" stroke="#281e47" strokeWidth="8"/>
    <rect x="283" y="-79" width="10" height="61" rx="5" fill="#ffe5c7"/>
  </g>)}
</g>;

type ActorProps = {mode:Act; f:number; fps:number; beat:number; talk:number};
export const Sketch: React.FC<ActorProps> = ({mode,f,fps,beat,talk})=>{
  const [title,tag,bg,light]=sets[mode];
  const night=mode==="snooze", gym=mode==="lift";
  const d=(f-beat)*30/fps, t=f*30/fps;
  const anticipation=ease((d+13)/10)*(1-ease((d+3)/5));
  const payoff=spring({frame:f-beat,fps,config:{damping:12,stiffness:153}});
  const flying=ramp(d/24), raise=ease((d+12)/12);
  const settle=d<0?0:Math.exp(-d/6)*Math.sin(d*.7);
  const x=night?405:gym?540:430;
  const y=night?785: gym?805:735;
  const bx=x+(night? -38*anticipation+18*settle :gym? 4*Math.sin(t*1.6)*(1-raise): -55*anticipation+32*settle);
  const by=y+8*Math.sin(t/11)+(gym?38*anticipation-45*raise:24*anticipation-22*settle);
  const angle=night? (d < -22 || d>19 ? -10:8) : gym? 2*Math.sin(t)*(1-raise): -15*anticipation+12*settle;
  const mood:HantelekMood = night?(d < -22 || d>19?"sleep":d<0?"remind":"happy"):
    d>=0?"happy":gym?"think":"hello";
  const barY=962-485*raise-18*settle;
  const rightX=night?733-60*anticipation: gym?737:628+83*raise-134*anticipation;
  const rightY=night?791-84*anticipation-27*payoff:gym?barY:768-70*raise+38*anticipation;
  const leftX=gym?343:bx-230, leftY=gym?barY:by+68+24*Math.sin(t/8);
  const hand=(hx:number,hy:number,side:number)=> <g transform={move(hx,hy,side*(gym?0:-16))}>
    <rect x="-46" y="-38" width="92" height="76" rx="35" fill="#fff7ed" stroke="#2d2056" strokeWidth="8"/>
    <rect x="-34" y="-25" width="44" height="10" rx="5" fill="white"/>
    <ellipse cx={-side*26} cy="17" rx="23" ry="17" fill="#ffdfca" stroke="#2d2056" strokeWidth="6"/>
  </g>;
  const arm=(hx:number,hy:number,side:number)=> <path d={"M"+(bx+side*144)+" "+by+" Q"+(bx+side*(gym?293:206))+" "+(by+78)+" "+hx+" "+hy}
    stroke="#9471e2" strokeWidth="31" fill="none" strokeLinecap="round"/>;
  return <AbsoluteFill style={{fontFamily:display}}>
    <svg viewBox="0 0 1080 1920" width="1080" height="1920">
      <defs>
        <radialGradient id="stage-light"><stop stopColor={light} stopOpacity=".44"/><stop offset="1" stopColor={bg} stopOpacity=".05"/></radialGradient>
      </defs>
      <rect x="86" y="350" width="908" height="742" rx="120" fill={bg}/>
      <circle cx="540" cy="730" r="457" fill="url(#stage-light)"/>
      {night?<g>
        <path d="M770 425a83 83 0 1 0 96 111a90 90 0 0 1 -96 -111" fill="#ffe198"/>
        {Array.from({length:18},(_,i)=><circle key={i} cx={162+i*107%736} cy={421+i*77%296} r={3+2*Math.sin(t/9+i)} fill="white"/>)}
        <rect x="122" y="845" width="836" height="174" rx="76" fill="#9681ee"/>
        <rect x="141" y="816" width="507" height="153" rx="74" fill="#ddd6ff"/>
      </g>:gym?<g opacity=".43" stroke={light} strokeWidth="9">
        {[175,905].map(xx=><path key={xx} d={"M"+xx+" 459v540"} strokeDasharray="12 23"/>)}
        <path d="M145 956H935M130 986H950"/>
      </g>:<g fill="#fff" opacity=".14">
        {[0,1,2].map(i=><g key={i} transform={move(210+i*255-25*Math.sin(t/22+i),480+i%2*98)}>
          <rect y="0" width="156" height="47" rx="24"/><circle cx="69" r="48"/>
        </g>)}
      </g>}
      <ellipse cx={x} cy={gym?1015:981} rx="213" ry="23" fill="#100d37" opacity=".25"/>
      {arm(leftX,leftY,-1)}{arm(rightX,rightY,1)}
    </svg>
    <div style={{position:"absolute",left:bx-256,top:by-269,transform:"rotate("+angle+"deg)"}}>
      <Hantelek size={512} frame={f} talk={talk} mood={mood} id="sketch" grounded={false}/>
    </div>
    <svg style={{position:"absolute"}} viewBox="0 0 1080 1920" width="1080" height="1920">
      {gym?<g transform={move(540,barY,2*settle)}><Bar/></g>:night?
        <g transform={move(817+590*flying,834-325*4*flying*(1-flying)+210*flying, d<0?Math.sin(t*1.5)*12:450*flying)}><Clock/></g>:
        <g transform={move(rightX+32+644*flying,rightY-69-303*flying-96*Math.sin(flying*Math.PI),-12-18*Math.sin(flying*Math.PI))}><Plane/></g>}
      {hand(leftX,leftY,-1)}{hand(rightX,rightY,1)}
      {d>=0&&d<20&&Array.from({length:12},(_,i)=>{
        const r=80+9*d;
        return <path key={i} transform={move(gym?540:790,gym?475:710,i*30)} d={"M"+r+" 0h38"} stroke={i%2?"#ffe36f":"white"} strokeWidth={11*(1-d/20)} strokeLinecap="round"/>;
      })}
      {night&&d<0&&<path d="M688 777q-20 36 -4 75M660 762q-27 53 -6 99M943 777q20 36 4 75" stroke="#ffe292" strokeWidth="11" strokeLinecap="round" fill="none" opacity={.6+.4*Math.sin(t/2)}/>}
    </svg>
    <div style={{position:"absolute",top:225,width:"100%",textAlign:"center",fontWeight:800,fontSize:68,color:"white",letterSpacing:-2}}>{title}</div>
    <div style={{position:"absolute",top:1034,alignSelf:"center",fontWeight:800,fontSize:45,color:"#211731",background:light,
      padding:"18px 40px",borderRadius:90,transform:"scale("+payoff+")"}}>{tag}</div>
  </AbsoluteFill>;
};
