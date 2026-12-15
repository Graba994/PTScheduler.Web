// Metres, +Y up, +Z forward. Pose sampling is independent of the UI and frame rate.
export const exercises = {
    Barbell_Squat: {period:5, yaw:1.04, height:2.16, center:0.93, phases:['Zejście','Powrót']},
    Pushups: {period:4, yaw:1.03, height:1.48, center:0.32, phases:['Opuszczanie','Powrót']},
    Pullups: {period:4, yaw:2.55, height:2.68, center:1.41, phases:['Podciąganie','Opuszczanie']}
};
export const add=(a,b)=>a.map((v,i)=>v+b[i]);
export const sub=(a,b)=>a.map((v,i)=>v-b[i]);
export const mul=(a,s)=>a.map(v=>v*s);
export const unit=a=>mul(a,1/(Math.hypot(...a)||1));
export const cross=([x,y,z],[a,b,c])=>[y*c-z*b,z*a-x*c,x*b-y*a];
const mix=(a,b,t)=>add(a,mul(sub(b,a),t));
const X=[1,0,0], Y=[0,1,0], Z=[0,0,1];

// Solve the arm as two rigid bones with the elbow on the requested side of the reach axis.
function elbow(a,b,hint) {
    const axis=unit(sub(b,a)), length=Math.hypot(...sub(b,a));
    const along=(length*length+.308**2-.276**2)/(2*length);
    const bend=unit(cross(axis,cross(hint,axis)));
    return add(add(a,mul(axis,along)),mul(bend,Math.sqrt(Math.max(0,.308**2-along**2))));
}

export function pose(id,phase) {
    const squat=id==='Barbell_Squat', push=id==='Pushups';
    // 2-1-1-1 squat and two-second controlled phases for the other drills.
    const time=phase*exercises[id].period;
    const drive=squat ? Math.min(1,time/2,Math.max(0,4-time)) : Math.min(time,4-time)/2;
    const u=drive*drive*(3-2*drive);
    let tilt, hip, ankle, knee, bar;
    if(squat) {
        const a=.055+.50*u+.056*Math.sin(Math.PI*u), b=.065+1.45*u;
        // Project bones onto the sagittal plane as the knees move outwards.
        const lateralKnee=.164+.064*u;
        const tibia=Math.sqrt(.432**2-(lateralKnee-.18)**2);
        const femur=Math.sqrt(.441**2-(lateralKnee-.093)**2);
        ankle=[0,.092,-.045];
        knee=add(ankle,[0,tibia*Math.cos(a),tibia*Math.sin(a)]);
        hip=add(knee,[0,femur*Math.cos(b),-femur*Math.sin(b)]);
        tilt=Math.asin((.02-hip[2])/.55)+.13;
    } else if(push) {
        // Pivot on the balls of the feet, keep the hip on the line through shoulder and ankle.
        const h=.63-.436*u;
        ankle=[0,.132,-.836];
        tilt=Math.acos((h-ankle[1])/1.427);
        const line=[0,Math.cos(tilt),Math.sin(tilt)];
        knee=add(ankle,mul(line,.432));
        hip=add(knee,mul(line,.441));
    } else {
        tilt=-.04-.21*u;
        hip=[0,1.24+.547*u,-.015-.023*u];
        knee=add(hip,[0,-.43,.10]);
        ankle=add(knee,[0,-.376,-.213]);
        bar=[0,2.38,0];
    }
    const up=[0,Math.cos(tilt),Math.sin(tilt)],front=[0,-Math.sin(tilt),Math.cos(tilt)];
    const body=(x,y,z)=>add(add(hip,[x,0,0]),add(mul(up,y),mul(front,z)));
    if(squat) bar=body(0,.555,-.088);
    const sides=[-1,1].map(s=>{
        const shoulder=body(.203*s,.554, push?-.009*(1-u):0);
        const wrist=push ? [s*.294,.071,.556] : add(bar,[s*(squat?.365:.352),-.031,squat?-.021:0]);
        const joint=elbow(shoulder,wrist,push?[s*.62,0,-1]:squat?[s*.1,-1,-.38]:[s*.66,-1,-.69]);
        return {s,shoulder,wrist,elbow:joint,hip:body(.093*s,0,0),
            knee:add(knee,[s*(squat?.164+.064*u:.084),0,0]),
            ankle:add(ankle,[s*(squat?.18:.09),0,0])};
    });
    return {squat,push,bar,body,up,front,tilt,hip,sides,u};
}

// Each shape has a local vertical axis and a forward direction.
export function athlete(id,phase,draw) {
    const {squat,push,bar,front,sides}=pose(id,phase);
    const pull=!push&&!squat;
    const dark='#26263e', shoe='#444864', light='#fcfcff';
    const active=squat?'#22daca':push?'#ff526e':'#ac78ff';
    const aux=squat?'#e495bd':push?'#ffa878':'#6aaaff';
    const part=(type,center,axis,width,length,depth,color,face=front)=>draw(type,center,axis,[width,length,depth],color,face);

    const bone=(type,a,b,w,d,color,face=front)=>part(type,mix(a,b,.5),sub(b,a),w,Math.hypot(...sub(b,a)),d,color,face);
    const rod=(a,b,r,c)=>bone('tube',a,b,r,r,c,Z);
    // Soft contact shadows in world space, beneath hand and foot placements.
    if(pull) part('shadow',[0,.18,0],Y,.36,1,.26,dark,Z);
    for(const {ankle,wrist} of sides){
        if(!pull) part('shadow',[ankle[0],0,ankle[2]+.025],Y,.154,1,.257,dark,Z);
        if(push) part('shadow',[wrist[0],0,wrist[2]+.06],Y,.15,1,.22,dark,Z);
    }
    if(push) part('shadow',[0,0,0],Y,.43,1,1,dark,Z);
    if(bar){
        const half=squat?.89:.68;
        rod(add(bar,[-half,0,0]),add(bar,[half,0,0]),.017,'#9babc7');
        for(const s of [-1,1]){
            const sleeve=(v,len,r,c)=>part('tube',add(bar,[s*v,0,0]),X,r,len,r,c,Z);
            if(squat) {
                sleeve(.685,.20,.027,'#b6bedc');
                sleeve(.633,.058,.176,'#30304e');
                sleeve(.669,.021,.159,'#6b56c6');
                sleeve(.692,.03,.146,'#414461');
                sleeve(.711,.012,.07,'#b4b8dd');
                sleeve(.73,.026,.036,active);
                sleeve(.888,.006,.02,'#dedaff');
            }else{
                sleeve(.355,.227,.021,dark);
                sleeve(.466,.018,.023,active);
                sleeve(.658,.045,.045,'#676682');
                rod([s*.658,2.38,0],[s*.658,2.84,0],.023,'#646b8b');
            }
        }
    }
    for(const {s,ankle,knee} of sides){
        const shin=sub(knee,ankle);
        bone('tube',ankle,add(ankle,mul(shin,.135)),.043,.044,dark,Z);
        const shoeUp=push?[0,.15,-.989]:pull?[0,.82,.57]:Y;
        const toe=push?[0,-.989,-.15]:pull?[0,-.57,.82]:[s*.23,0,.973];
        const foot=(h,d)=>add(ankle,add(mul(shoeUp,h),mul(toe,d)));
        const length=push?.216:.28;
        const center=push?.018:.052;
        part('trainer',foot(-.029,center),toe,.059,length,.066,shoe,shoeUp);
        part('tube',foot(-.077,center),shoeUp,.061,.029,length*.51,light,toe);
        part('tube',foot(-.060,center),shoeUp,.06,.008,length*.51,'#8e71ff',toe);
        for(let i=0;i<3;i++)part('tube',foot(.01-i*.008,.036+i*.019),shoeUp,.037,.008,.005,light,toe);
    }
}
