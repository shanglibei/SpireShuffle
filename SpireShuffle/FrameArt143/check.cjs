// Check the lossless RGBA files which are embedded in the production DLL.
const {W,H,N,COLS,out,fs,path,scales}=require('./draw.cjs');
const assert=require('node:assert/strict');
const sharp=require('sharp');
const {sample}=require('./field.cjs');
async function check(){
 const files=fs.readdirSync(out).filter(s=>s.endsWith('.png')).sort();
 assert.deepEqual(files,['glow0','glow2','glow3','glow4','glow5','light0','light2','light3','light4','light5'].map(s=>s+'.png'));
 let total=0,interior=0,edge=0;
 for(const file of files){
  const motion=file.startsWith('light'),n=motion?N:1,cols=motion?COLS:1;
  const rank=Number(file.at(-5)),s=motion?scales[rank]:1,w=W*s,h=H*s;
  const {data,info}=await sharp(path.join(out,file)).ensureAlpha().raw().toBuffer({resolveWithObject:true});
  assert.equal(info.width,w*cols); assert.equal(info.height,h*n/cols); assert.equal(info.channels,4);
  const changes=[];let peak=0;
  for(let k=0;k<n;k++){
   let nz=0,diff=0;
   const origin=index=>(Math.floor(index/cols)*h*info.width+(index%cols)*w)*4;
   let offset=origin(k)+3,prev=origin((k+n-1)%n)+3;
   for(let y=0;y<h;y++)for(let x=0;x<w;x++){
    const j=(y*info.width+x)*4;
    const alpha=data[offset+j]; total++;
    const xx=Math.abs((x+.5)/s-W/2),yy=Math.abs((y+.5)/s-H/2);
    const d=Math.hypot(Math.max(xx-124,0),Math.max(yy-185,0))-24.8;
    if(d<=-8){interior++;if(alpha)throw Error(file+' '+k+' inner leak '+x+','+y)}
    if(x<2||y<2||x>=w-2||y>=h-2){edge++;if(alpha)throw Error(file+' '+k+' gutter leak')}
    if(!alpha)assert.equal(data[offset+j-3]|data[offset+j-2]|data[offset+j-1],0,'nonzero invisible colour');
    if(alpha)nz++;
    peak=Math.max(peak,alpha);
    diff+=Math.abs(alpha-data[prev+j]);
   }
   assert.ok(nz>100,file+' frame '+k+' empty');
   if(motion){assert.ok(diff>0,'frozen frame');changes.push(diff)}
  }
  if(motion){
   const avg=changes.reduce((a,b)=>a+b,0)/N;
   const seam=changes[0]/avg;
   assert.ok(seam<2.5,file+' seam jump '+seam);
   // Sample the four straight edges and all four rounded corners. Light
   // should rise as the crest arrives at each station, then taper away.
   const stations=[0,.103,.25,.397,.5,.603,.75,.897];
   const level=(frame,u)=>{
    const [x,y,nx,ny]=sample(u);
    let weighted=0;
    const index=(frame+n)%n;
    const cell=(Math.floor(index/cols)*h*info.width+(index%cols)*w)*4;
    for(let d=0;d<13;d+=2){
      const xx=Math.floor((x+W/2+nx*d)*s),yy=Math.floor((y+H/2+ny*d)*s);
      const k=cell+(yy*info.width+xx)*4;
      weighted+=(data[k]*.24+data[k+1]*.54+data[k+2]*.22)*data[k+3]/255;
    }
    return weighted;
   };
   for(let u of stations){
    const index=Math.round(u*n);
    const arriving=[-1,0,1,2].reduce((a,f)=>a+level(index+f,u),0);
    const away=[-1,0,1,2].reduce((a,f)=>a+level(index+f+n/2,u),0);
    assert.ok(arriving>away*1.20,file+' weak crest at '+u+' ('+arriving+'/'+away+')');
   }
   console.log(file,'stations='+stations.length,'frames='+n,'maxAlpha='+peak,'loopDelta/mean='+seam.toFixed(3));
  }else console.log(file,'maxAlpha='+peak);
 }
 console.log('PASS static=5 animated=600 pixels='+total+' safeInterior='+interior+' clearGutters='+edge);
}
check().catch(e=>{console.error(e);process.exitCode=1});
