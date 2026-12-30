// Run with Node 22 in a directory containing the MakeHuman data files listed in the asset notes.
import fs from 'node:fs';
const read=f=>fs.readFileSync(f,'utf8');
const source=read('base.obj');
const v=source.split('\n').filter(l=>l.startsWith("v ")).map(l=>l.trim().split(/\s+/).slice(1).map(Number));
const female=process.argv.includes('--female');
const sex=female?'female':'male';
for(const file of [`caucasian-${sex}-young.target`,`universal-${sex}-young-maxmuscle-averageweight.target`]){
 for(const l of read(file).split('\n')) if(/^\d/.test(l)){
    const [i,...d]=l.trim().split(/\s+/).map(Number);
    const strength=female && file.startsWith('universal') ? .34 : 1;
    v[i]=v[i].map((x,j)=>x+d[j]*strength);
 }
}
const faces=source.split('g body')[1].split('g helper')[0].split('\n').filter(l=>l.startsWith('f ')).map(l=>l.trim().split(/\s+/).slice(1).map(x=>parseInt(x)-1));
const count=1+Math.max(...faces.flat());
const weights=Array.from({length:count},()=>new Map());
function bucket(k){
 const side=k.endsWith('.L')?0:6;
 if(k.startsWith('upperleg'))return 2+side;
 if(k.startsWith('lowerleg'))return 3+side;
 if(/^(foot|toe)/.test(k))return 4+side;
 if(k.startsWith('upperarm'))return 5+side;
 if(k.startsWith('lowerarm'))return 6+side;
 if(/^(wrist|meta|finger)/.test(k))return 7+side;
 if(/^(breast|clavicle|spine|root|pelvis|shoulder|neck01)/.test(k))return 0;
 return 1;
}
for(const [k,rows] of Object.entries(JSON.parse(read('default_weights.mhw')).weights)){
 const b=bucket(k);
 for(const [i,w] of rows){
    if(i<count)weights[i].set(b,(weights[i].get(b)||0)+w);
 }
}
// Register the female mesh to the shared bind pose using joint centres
// from default.mhskel. Blend corrections across joints before generating normals.
if(female){
 const joints=[[0,.028,.173],[0,6.511,.407],[.955,.028,.173],[1.354,-3.694,.479],[1.661,-7.502,.297],[1.554,4.559,.209],[3.134,2.830,.248],[4.238,1.622,1.608]];
 const bind=[[0,1.152,-.038],[0,7.828,.47],[1.098,1.152,-.038],[1.525,-3.109,.307],[1.964,-7.458,.189],[1.882,5.815,.214],[3.553,3.899,.192],[4.882,2.634,2.068]];
 for(let i=0;i<count;i++){
    const p=[0,0,0];
    let sum=0;
    for(const [id,w] of weights[i]){
        const j=id>7?id-6:id;
        const dest=bind[j],src=joints[j];
        for(let k=0;k<3;k++){
            const sign=k===0&&id>7?-1:1;
            const scale=j===1?1.06:k===1?1.1:k===0&&j>=5?1.09:1.04;
            p[k]+=w*(dest[k]*sign+(v[i][k]-src[k]*sign)*scale);
        }
        sum+=w;
    }
    v[i]=p.map(x=>x/sum);
 }
}
const indices=[];
const normals=Array.from({length:count},()=>[0,0,0]);
function tri(a,b,c){
 indices.push(a,b,c);
 const u=v[b].map((x,k)=>x-v[a][k]),w=v[c].map((x,k)=>x-v[a][k]);
 const n=[u[1]*w[2]-u[2]*w[1],u[2]*w[0]-u[0]*w[2],u[0]*w[1]-u[1]*w[0]];
 for(const i of [a,b,c])for(let k=0;k<3;k++)normals[i][k]+=n[k];
}
for(const [a,b,c,d] of faces){tri(a,b,c);if(d!==undefined)tri(a,c,d);}
// Approximate local diffuse occlusion with oriented surface elements.
// The accumulated triangle normal has magnitude six times vertex area.
// Store the blocked fraction in the unused byte of each packed vertex.
const patches=normals.map(n=>{
    const len=Math.hypot(...n)||1e-10;
    return {normal:n.map(c=>c/len),area:len/6};
});
const cells=new Map();
const key=(x,y,z)=>x*4096+y*64+z;
for(let i=0;i<count;i++){
    const cell=key(...v[i].map(Math.floor));
    if(!cells.has(cell))cells.set(cell,[]);
    cells.get(cell).push(i);
}
function occlusion(i){
    const [x,y,z]=v[i],n=patches[i].normal;
    const origin=key(Math.floor(x),Math.floor(y),Math.floor(z));
    let blocked=0;
    for(let a=-1;a<=1;a++)for(let b=-1;b<=1;b++)for(let c=-1;c<=1;c++){
        const bucket=cells.get(origin+key(a,b,c));
        if(!bucket)continue;
        for(const j of bucket){
            const dx=v[j][0]-x,dy=v[j][1]-y,dz=v[j][2]-z;
            const r2=dx*dx+dy*dy+dz*dz;
            if(r2>=1||r2<.00001)continue;
            const p=patches[j],m=p.normal;
            const receive=n[0]*dx+n[1]*dy+n[2]*dz;
            const emit=-(m[0]*dx+m[1]*dy+m[2]*dz);
            if(receive>0&&emit>0)
                blocked+=receive*emit/r2*p.area/(Math.PI*r2+p.area)*(1-r2)**2;
        }
    }
    return Math.round(255*(1-Math.exp(-blocked)));
}
const raw=Buffer.alloc(4+count*18+indices.length*2);
raw.writeUInt32LE(count);
for(let i=0;i<count;i++){
 const offset=4+i*18;
 const normal=normals[i],length=Math.hypot(...normal)||1;
 for(let k=0;k<3;k++){
    raw.writeInt16LE(Math.round(v[i][k]*3000),offset+k*2);
    raw.writeInt8(Math.round(normal[k]/length*127),offset+6+k);
 }
 raw[offset+9]=occlusion(i);
 const w=Array.from(weights[i]).sort((a,b)=>b[1]-a[1]).slice(0,4);
 if(!w.length)throw Error('Missing weight '+i);
 const total=w.reduce((x,a)=>x+a[1],0);
 w.forEach(([b,n],j)=>{raw[offset+10+j]=b;raw[offset+14+j]=Math.round(255*n/total);});
}
indices.forEach((value,i)=>raw.writeUInt16LE(value,4+count*18+i*2));
fs.writeFileSync(female?'trainer-f.bin':'trainer.bin',raw);
console.log(count,indices.length,raw.length);
