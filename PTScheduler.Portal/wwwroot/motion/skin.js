import {add,sub,mul,unit,cross} from './athlete.js';

const X=[1,0,0], Y=[0,1,0], Z=[0,0,1];
const axes=(along,side)=>{
    const y=unit(along), z=unit(cross(side,y)), x=cross(y,z);
    return [x,y,z];
};
function transform(from,to,bind,current,scale) {
    const m=[];
    for(let i=0;i<3;i++){
        for(let j=0;j<3;j++){
            let n=0;
            for(let k=0;k<3;k++) n+=bind[k][i]*current[k][j]*scale[k];
            m.push(n);
        }
        m.push(0);
    }
    for(let i=0;i<3;i++)m.push(to[i]-m[i]*from[0]-m[4+i]*from[1]-m[8+i]*from[2]);
    m.push(1);
    return m;
}
function segment(a,b,p,q,restPole,pole,w) {
    const rest=sub(b,a), live=sub(q,p);
    return transform(a,p,axes(rest,restPole),axes(live,pole),[w,Math.hypot(...live)/Math.hypot(...rest),w]);
}
export function headFrame(p){
    const angle=p.tilt*(p.squat?.37:p.push?.88:.51);
    const up=[0,Math.cos(angle),Math.sin(angle)];
    const front=cross(X,up);
    return {up,front,origin:p.body(0,p.female?.695:.677,.012)};
}
export function bones(p) {
    const {up,front,body,tilt,sides,push,squat}=p;
    const head=headFrame(p);
    const waist=p.female?.094:.107;
    const headScale=p.female?.097:.095;
    const matrices=[
        transform([0,1.152,-.038],p.hip,[X,Y,Z],[X,up,front],[waist,.116,p.female?.096:.10]),
        transform([0,7.089,.191],head.origin,[X,Y,Z],axes(head.up,X),[headScale,headScale,headScale])
    ];
    for(const {s,hip,knee,ankle,shoulder,elbow,wrist} of sides){
        const off=s>0?2:8;
        const h=[1.098*s,1.152,-.038],k=[1.525*s,-3.109,.307],a=[1.964*s,-7.458,.189];
        matrices[off]=segment(h,k,hip,knee,X,X,.106);
        matrices[off+1]=segment(k,a,knee,ankle,X,X,.101);
        const toe=push?[0,-.989,-.15]:squat?[s*.23,0,.973]:[0,-.57,.82];
        const right=unit(cross(Y,toe));
        matrices[off+2]=transform(a,ankle,[X,Y,Z],[right,cross(toe,right),toe],[.094,.095,.092]);
        const sh=[1.882*s,5.815,.214],el=[3.553*s,3.899,.192],wr=[4.882*s,2.634,2.068];
        const axis=cross(sub(el,sh),sub(wr,el)),hinge=cross(sub(elbow,shoulder),sub(wrist,elbow));
        matrices[off+3]=segment(sh,el,shoulder,elbow,axis,hinge,p.female?.098:.107);
        matrices[off+4]=segment(el,wr,elbow,wrist,axis,hinge,p.female?.097:.103);
        // Align the palm plane, not the forearm, with the ground.
        const palm=push?[s*.07,-.12,1]:[s*.04,1,.05];
        const bind=push?axes([s*.47,-.92,.98],[.68,-s*.44,-s*.77]):
            axes([s*.57,-.77,1.05],[.8,s*.44,-s*.22]);
        matrices[off+5]=transform(wr,push?add(wrist,[0,-.033,0]):wrist,
            bind,axes(palm,X),[.096,push?.099:.049,push?.078:.1]);
    }
    return new Float32Array(matrices.flat());
}
