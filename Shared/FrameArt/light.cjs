const {createCanvas,W,H,N,COLS,scales,out,fs,path,tau,cos,sin,clamp,fract,seeded,alpha,line,oval,light,star}=require('./draw.cjs');
const {L,glow,fill,sample,flow,fire,ease}=require('./field.cjs');
const sharp=require('sharp');
function softPoint(c,x,y,r,color,amp,vy){
 c.save();c.globalAlpha*=clamp(amp);
 light(c,x,y,r*4.2,color,.69,vy*.8);
 oval(c,x,y,r*.86,r*vy,alpha(color,.93));
 oval(c,x-.1,y-.1,r*.54,r*.74,alpha('#fffbd8',.87));
 c.restore()
}
function dust(c,r,t){
 const rand=seeded(2465+202*r);
 const count=r===4?100:r===5?146:0;
 for(let j=0;j<count;j++){
  const u=rand(),progress=fract(rand()+t*(rand()<.2?2:1));
  const [x,y,nx,ny]=sample(u);
  let speed=r===5?1.45:1;
  let distance=2+progress*(9+rand()*31);
  let drift=progress*(11+36*rand())*speed;
  let dx=nx*distance+ny*.13*drift+sin(rand()*tau+progress*tau)*3;
  let dy=ny*distance-drift*(.23+Math.abs(nx)*.77);
  let rr=(.50+1.15*rand()**2)*(r===5?.91:.92);
  let amp=clamp(1.5*sin(progress*Math.PI))*(.69+.31*cos(rand()*tau+tau*t*2));
  let a=x+dx,b=y+dy;
  let edge=ease(W/2-3,W/2-12,Math.abs(a))*ease(H/2-3,H/2-18,Math.abs(b));
  // Keep each particle's trajectory stable when another particle leaves the mask.
  const ink=r===5?(rand()<.4?'#ff520c':'#ffd457'):(rand()<.3?'#ffac16':'#ffe485');
  const stretch=r===5?1.53+rand()*1.5:1.26;
  if(amp*edge<.06||Math.abs(a)<147&&Math.abs(b)<207)continue;
  softPoint(c,a,b,rr,ink,amp*edge,stretch);
 }
}
function arc(c,start,length,seed,amount,t){
 const rand=seeded(seed);
 const n=Math.ceil(length/6), nodes=[], forks=[];
 let prev=0;
 for(let i=0;i<=n;i++){
   let f=i/n,j=sin(Math.PI*f);
   let v=start+(length*f+(rand()-.5)*4)/L;
   let [x,y,nx,ny]=sample(v);
   let d=3+(10.8+sin(f*11+t*tau*3)*4+sin(f*5+seed)*6)*j;
   d+=j*(11*(rand()-.5)+.39*prev);
   prev=d-9;
   d=clamp(d,1,27);
   nodes.push([x+nx*d,y+ny*d]);
   if(j>.6 && rand()>.72){
    let off=rand()>.25?1:-1;
    let fork=nodes.slice(-1);
    for(let k=1;k<=5;k++){
      let [xx,yy,ax,ay]=sample(v+off*(k*5+rand()*4)/L);
      let w=clamp(d+(k/5)*(25-d)+(rand()-.5)*8,1,29);
      fork.push([xx+ax*w,yy+ay*w]);
    } forks.push(fork)
   }
 }
 c.save();c.globalAlpha=clamp(amount);
 for(const [col,width] of [['#ff4a1040',7.5],['#ff8c2f8f',3.6],['#fff3bf',1.45]]){
   line(c,nodes,col,width);
   for(const f of forks)line(c,f,col,width*.57);
 }
 for(const i of [0,n])softPoint(c,...nodes[i],2.7,'#ff8b22',.9,1);
 c.restore()
}
// All highlights follow the same arclength as the light field.
function accents(c,r,t){
 if(r===0)return;
 const ink=[null,null,'#68dfff','#ce8dff','#ffd24d','#ff8b26'][r];
 const count=[0,0,9,17,28,36][r];
 for(let n=0;n<(r>=3?2:1);n++){
  const head=t-(r===5?.34:.33)*n;
  const [x,y,nx,ny]=sample(head),px=x+nx*4,py=y+ny*4;
  const amp=n?.52:1;
  const size=[0,0,6.4,9.2,13.2,14.4][r]*(.86+.17*cos((4*t+n)*tau));
  light(c,px,py,size*2.55,ink,amp*.83);
  light(c,px,py,size*1.19,'#fffbe9',amp*.97);
  star(c,px,py,size*(n?.57:1),ink,amp,.12+sin(t*tau*2)*.19,.67);
  const gen=seeded(339+n*11+r*551);
  for(let k=0;k<(n?count/2:count);k++){
   const age=fract(gen()+t*(gen()<.35?3:4));
   const drop=age*(.077+.11*gen());
   const [a,b,u,v]=sample(head-drop);
   const d=1.6+age*(6+gen()*(r===2?9:23))+sin(t*tau*3+gen()*tau)*1.55;
   const intensity=amp*(.79+.21*cos(t*tau*3+gen()*tau))*ease(1,.35,age);
   const radius=(r===5?1.3:1)+gen()*1.12;
   softPoint(c,a+u*d,b+v*d,radius,ink,intensity,r===5?1.7:1);
  }
 }
 if(r===5){
  for(let i=0;i<5;i++){
    const q=fract(t*2+i*.2), strength=ease(.016,.052,q)*ease(.18,.093,q);
    if(strength>.001)arc(c,t-.11+i*.012,77+19*i,1414+i*62+Math.floor(q*19),strength*.83,t);
  }
 }
 if(r>=4)dust(c,r,t);
}
// Clear a hard inner safe region and transparent gutters on every cell,
// including the low-resolution atlas used at small hand sizes.
function guard(a){
 let c=a.getContext('2d'), w=a.width,h=a.height;
 const b=c.getImageData(0,0,w,h),px=b.data;
 for(let y=0;y<h;y++)for(let x=0;x<w;x++){
  let k=(y*w+x)*4;if(!px[k+3])continue;
  let sx=W*(x+.5)/w-W/2,sy=H*(y+.5)/h-H/2;
  let d=Math.hypot(Math.max(0,Math.abs(sx)-124),Math.max(0,Math.abs(sy)-185))-24.8;
  let limit=ease(-8,-2,d)*ease(190,182,Math.abs(sx))*ease(261,249,Math.abs(sy));
  px[k+3]=Math.round(px[k+3]*limit);
  if(x<=1||y<=1||x>=w-2||y>=h-2||px[k+3]<3)px.fill(0,k,k+4);
 }
 c.save();c.resetTransform();c.putImageData(b,0,0);c.restore();return a;
}
function render(rank,frame){
 let s=scales[rank],t=frame/N,w=W*s,h=H*s;
 let field=rank===5?fire:flow.bind(null,rank);
 const a=fill(w,h,(b,p)=>field(b,p,t));
 const c=a.getContext('2d');c.save();c.scale(s,s);c.translate(W/2,H/2);
 c.lineJoin='round';c.lineCap='round';accents(c,rank,t);c.restore();
 return guard(a);
}
async function save(a,name){
 const file=path.join(out,name+'.png');
 const b=a.getContext('2d').getImageData(0,0,a.width,a.height);
 // Lossless RGBA. Preserve very low-alpha glow and keep the centre unpainted.
 await sharp(Buffer.from(b.data.buffer,b.data.byteOffset,b.data.byteLength),{raw:{width:a.width,height:a.height,channels:4}})
   .png({compressionLevel:9,adaptiveFiltering:true}).toFile(file);
 console.log(name,a.width,a.height,fs.statSync(file).size);
}
async function bake(){
 fs.mkdirSync(out,{recursive:true});
 for(let rank of [0,2,3,4,5])await save(guard(glow(rank)),'glow'+rank);
 for(const rank of [0,2,3,4,5]){
  const w=W*scales[rank],h=H*scales[rank],sheet=createCanvas(COLS*w,N/COLS*h),c=sheet.getContext('2d');
  for(let i=0;i<N;i++)c.drawImage(render(rank,i),i%COLS*w,Math.floor(i/COLS)*h);
  await save(sheet,'light'+rank);
 }
}
if(require.main===module)bake().catch(e=>{console.error(e);process.exitCode=1});
module.exports={bake,render,guard};
