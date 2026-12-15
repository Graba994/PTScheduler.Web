// Run with Node 22 in a directory containing the four MakeHuman data files listed in the asset notes.
import fs from 'node:fs';
const read=f=>fs.readFileSync(f,'utf8');
const source=read('base.obj');
const v=source.split('\n').filter(l=>l.startsWith("v ")).map(l=>l.trim().split(/\s+/).slice(1).map(Number));
for(const file of ['caucasian-male-young.target','universal-male-young-maxmuscle-averageweight.target']){
 for(const l of read(file).split('\n')) if(/^\d/.test(l)){
    const [i,...d]=l.trim().split(/\s+/).map(Number);
    v[i]=v[i].map((x,j)=>x+d[j]);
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
const indices=[];
const normals=Array.from({length:count},()=>[0,0,0]);
function tri(a,b,c){
 indices.push(a,b,c);
 const u=v[b].map((x,k)=>x-v[a][k]),w=v[c].map((x,k)=>x-v[a][k]);
 const n=[u[1]*w[2]-u[2]*w[1],u[2]*w[0]-u[0]*w[2],u[0]*w[1]-u[1]*w[0]];
 for(const i of [a,b,c])for(let k=0;k<3;k++)normals[i][k]+=n[k];
}
for(const [a,b,c,d] of faces){tri(a,b,c);if(d!==undefined)tri(a,c,d);}
const raw=Buffer.alloc(4+count*18+indices.length*2);
raw.writeUInt32LE(count);
for(let i=0;i<count;i++){
 const offset=4+i*18;
 const normal=normals[i],length=Math.hypot(...normal)||1;
 for(let k=0;k<3;k++){
    raw.writeInt16LE(Math.round(v[i][k]*3000),offset+k*2);
    raw.writeInt8(Math.round(normal[k]/length*127),offset+6+k);
 }
 const w=Array.from(weights[i]).sort((a,b)=>b[1]-a[1]).slice(0,4);
 if(!w.length)throw Error('Missing weight '+i);
 const total=w.reduce((x,a)=>x+a[1],0);
 w.forEach(([b,n],j)=>{raw[offset+10+j]=b;raw[offset+14+j]=Math.round(255*n/total);});
}
indices.forEach((value,i)=>raw.writeUInt16LE(value,4+count*18+i*2));
fs.writeFileSync('trainer.bin',raw);
console.log(count,indices.length,raw.length);
