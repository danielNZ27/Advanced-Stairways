// Procedural, seamless material library. Run with Node to regenerate the mod assets.
const fs=require('fs'), path=require('path'), zlib=require('zlib');
const dir=path.join(__dirname,'../Automatic Stairs/Icons/Finishes');
fs.mkdirSync(dir,{recursive:true});
function png(id,w,h,fn){
 const bytes=Buffer.alloc((w*3+1)*h);
 for(let y=0;y<h;y++) for(let x=0;x<w;x++){
   const rgb=fn(x,y);
   for(let i=0;i<3;i++)bytes[(w*3+1)*y+1+3*x+i]=Math.max(0,Math.min(255,Math.round(rgb[i])));
 }
 const int=n=>{let b=Buffer.alloc(4); b.writeUInt32BE(n>>>0);return b};
 function chunk(name,data){
   const s=Buffer.concat([Buffer.from(name),data]);
   return Buffer.concat([int(data.length),s,int(zlib.crc32(s))]);
 }
 fs.writeFileSync(path.join(dir,id+'.png'),Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),
 chunk('IHDR',Buffer.concat([int(w),int(h),Buffer.from([8,2,0,0,0])])),
 chunk('IDAT',zlib.deflateSync(bytes)),chunk('IEND',Buffer.alloc(0))]));
}
const families=[
 ['Classic','Concrete|Stone|Timber|Brick|Slate|Clay tile|Marble|Checker plate','97978f 697786 995f32 99432b 384452 c46a38 d6d1c6 737e89'],
 ['Concrete','Chalk|Pearl|Ash|Smoke|Graphite|Sand|Rose|Sage','dfddd3 bfbeb6 959693 686969 373e42 c2a985 b89284 748579'],
 ['Terrazzo','Ivory|Blush|Ocean|Storm|Pistachio|Amber|Coral|Noir','d6cbb3 ce9994 366d7e 717b8c 829778 bf924f b46148 373336'],
 ['Sandstone','Dune|Oat|Honey|Mesa|Buff|Red rock|Fossil|Cocoa','d6b68d c3b89f c49150 b47656 e2cba8 995340 998572 6c574d'],
 ['Granite','Snow|Silver|Blue|Salt|Rose|Forest|Basalt|Jet','e1dfd4 a9abad 677789 8f8c87 a97970 455e55 424446 29292b'],
 ['Marble','Carrara|Alabaster|Gold|Jade|Verona|Lapis|Bordeaux|Midnight','eae7df d5cabb c6a96d 417361 ab725b 324969 653c46 24252c'],
 ['Brick','Russet|Warehouse|Fireclay|Cream|Brownstone|Clinker|Whitewash|Charcoal','af583c 904436 c1754b d3bd98 785143 69403a c9beb4 474345'],
 ['Pavers','Plaza|Limestone|Old town|Quayside|Cobble|Tuscan|Rain|Obsidian','aaa59a cec1a8 918375 6b7c85 696964 aa7157 414f5e 35363a'],
 ['Tile','Porcelain|Glacier|Azure|Bottle|Saffron|Paprika|Lilac|Ink','eae5dd 9fc4c7 276398 246254 dc9c30 bb5032 887899 35354b'],
 ['Mosaic','Monochrome|Mint|Marine|Ochre|Olive|Clay|Ruby|Violet','414247 58998c 316792 cc983a 778549 995b48 893245 775581'],
 ['Planks','Birch|Maple|Oak|Cedar|Teak|Walnut|Mahogany|Ebony','d7bd91 c89c65 b7844a a86339 84522f 60402a 763826 352b29'],
 ['Timber','Driftwood|Weathered|Redwood|Pine|Chestnut|Burnt|White oak|Smoked','a89b88 868178 8e4132 b6925a 724426 302824 c2af93 665749'],
 ['Bamboo','Straw|Natural|Sunset|Caramel|Olive|Coffee|Moss|Black','dfc484 c69f50 c48340 975d31 887b44 6a4328 5b653d 42372f'],
 ['Brushed','Aluminium|Steel|Titanium|Gunmetal|Brass|Bronze|Copper|Rose gold','c8cdd0 828d94 606975 373d44 c9a255 906137 b46a46 c58b79'],
 ['Patina','Verdigris|Sea glass|Corten|Rust|Foundry|Old brass|Oxide|Zinc','42887a 75a79a 9b4f32 863c22 564c42 937c4c 556356 899697'],
 ['Tread plate','Silver|Iron|Coal|Blue|Yellow|Orange|Army|Red','9fa7ac 646b70 34383b 3b6384 e6ad26 de6924 576040 a23325'],
 ['Enamel','White|Black|Safety red|Gold|Orange|Emerald|Sky|Navy','eeede5 222629 d5362d f4be22 ed711c 167052 2895c9 1e385d'],
 ['Fluted','Ivory|Sand|Concrete|Iron|Cobalt|Copper|Green|Carbon','d5ccbd c2a16c 8e9090 676d74 31569a b36947 456955 34383e'],
 ['Weave','Platinum|Denim|Marine|Pine|Graphite|Wine|Copper|Black','a8abae 47698d 2e455d 335548 494e56 713849 94674b 25292e'],
 ['Rubber','Ash|Charcoal|Track red|Orange|Lime|Aqua|Blue|Plum','8d9093 292c30 a04035 ce652b 7eab43 2a928e 335d96 704261']
];
const names=[];
const {sin,cos,abs,exp,PI}=Math;
const rand=(x,y,seed)=>{let n=Math.imul(x+31*seed,374761393)+Math.imul(y+seed,668265263);n=Math.imul(n^(n>>>13),1274126177);return ((n^(n>>>16))>>>0)/4294967296-.5;};
families.forEach(([group,labels,colors],g)=>labels.split('|').forEach((name,k)=>{
 const id=names.length;
 names.push([group,name]);
 const base=colors.split(' ')[k].match(/../g).map(c=>parseInt(c,16));
 const mode=g||[1,7,10,6,7,8,5,15][k];
 png(id,256,256,(x,y)=>{
 const u=x*PI/128,v=y*PI/128,r=rand(x,y,id),h=rand(x>>2,y>>2,id);
 const waves=sin(3*u+cos(2*v))+sin(4*v+2*sin(u))+cos(11*u+8*v);
 let f=1, mix=0,other=[219,213,198];
 switch(mode){
 case 1: f+=r*.105+h*.05+waves*.019;break;
 case 2:case 4:{let scale=mode===2?8:4;let a=x/scale,b=y/scale,p=a|0,q=b|0;
 let dx=a-p-.5-rand(p,q,id)*.6,dy=b-q-.5-rand(q,p,id)*.6;
 f+=r*.15+(dx*dx+dy*dy<.1?rand(p,q,id+30)*1.2:h*.12);break;}
 case 3:f+=.09*sin(9*v+2*sin(u)+.4*waves)+.055*sin(23*v+sin(u)*4)+.12*r;break;
 case 5:{let t=abs(sin(2*u-v+sin(u+2*v)+.34*sin(4*u+6*v)+.08*waves+.09*r));mix=.68*exp(-t*17)+.19*exp(-t*4);if(k<3)other=[76,73,74];f+=waves*.025;break;}
 case 6:case 7:case 8:case 9:{let s=mode===6?16:mode===7?64:mode===8?32:16;
 let row=(y/s)|0,w=mode<8?s*2:s,col=(x+(mode<8?(row%2)*s:0))%256;
 f+=.23*rand(row,(col/w)|0,id)+r*.075;
 if(mode===9 && (row+((col/w)|0))%2)mix=.78;
 if(col%w<1||y%s<1){mix=mode===6?.58:0;f=.43}
 else if(col%w===1||y%s===1)f+=.16;break;}
 case 10:case 11:case 12:{let w=mode===10?32:mode===11?64:16,p=(y/w)|0;
 f+=rand(0,p,id)*.25+.095*sin(64*v+sin(u*2+p)*2+.4*waves)+r*.08;
 if(y%w===0)f=.44;else if(y%w===1)f+=.18;
 if(mode===12 && (x+p*37)%128<2)f*=.71;break;}
 case 13:f+=.15*rand(1,y,id)+.06*sin(v*2)+r*.048;break;
 case 14:f+=.09*waves+r*.19;mix=Math.max(0,.34*waves+h*.33);other=[62,59,51];break;
 case 15:{let a=x%16-8,b=y%16-8,t=((x>>4)+(y>>4))%2?a+b:a-b;f+=a*a+b*b<44&&abs(t)<3?(t>=0?.38:-.33):.05*r;break;}
 case 16:f+=.028*r+.008*waves;break;
 case 17:f+=.18*sin(32*u)+.045*r;break;
 case 18:f+=.22*sin(16*(u+v))*sin(16*(u-v))+.08*sin(64*v);break;
 case 19:f+=.18*r+((x%16-8)**2+(y%16-8)**2<25?.12:-.13);break;
 }
 return base.map((c,i)=>c*f*(1-mix)+other[i]*mix);
 });
}));
fs.writeFileSync(path.join(dir,'catalog.json'),JSON.stringify(names));
function diagram(name,draw){
 let lines=[];
 const line=(a,b,c,d,r=2,color=[204,228,239])=>lines.push([a,b,c-a,d-b,r/2,color]);
 draw(line);
 png(name,120,72,(x,y)=>{
 let rgb=[29,45,57];
 for(const [a,b,u,v,r,c] of lines){
 let t=Math.max(0,Math.min(1,((x-a)*u+(y-b)*v)/(u*u+v*v)));
 if((x-a-t*u)**2+(y-b-t*v)**2<=r*r)rgb=c;
 }
 return rgb;
 });
}
for(let k=0;k<8;k++)diagram('r'+k,l=>{
 const wood=[203,145,88], steel=[184,207,219];
 l(9,63,111,45,5);
 if(k===3)return;
 if(k===7)l(13,39,107,22,40,steel);
 for(let x=14;x<110;x+=46)l(x,62-(x-14)*.18,x,23-(x-14)*.18,k===6?6:3,k===6?wood:steel);
 l(14,23,106,6,4,k===6?wood:steel);
 if(k===0||k===6)l(14,43,106,26,k===6?7:3,k===6?wood:steel);
 if(k===1||k===4)l(14,55,106,38);
 if(k===1)for(let x=19;x<106;x+=6)l(x,54-(x-14)*.18,x,23-(x-14)*.18);
 if(k===2||k===5)for(let i=1;i<=4;i++)l(14,23+i*8,106,6+i*8,k===2?1.2:5,k===2?steel:wood);
 if(k===4)for(let i=0;i<2;i++){l(14+i*46,23-i*8,60+i*46,47-i*8);l(14+i*46,55-i*8,60+i*46,15-i*8)}
});
for(let k=0;k<6;k++)diagram('s'+k,l=>{
 const c=k===5?[204,147,91]:[193,212,221];
 l(18,7,102,7,6);l(15,66,105,66,2,[102,133,137]);if(k===2)return;
 l(32,13,88,13,5,c);
 if(k===0||k===3){l(60,18,60,61,k===0?19:15,c);l(44,19,76,19,7,c);l(45,61,75,61,7,c);if(k===3)l(56,24,56,56,3,[245,248,248]);}
 if(k===4){l(60,63,60,40,10,c);l(60,42,38,15,7,c);l(60,42,82,15,7,c)}
 if(k===1||k===5){for(const sign of [-1,1]){let a=60+sign*17,b=60+sign*(k===1?17:25);l(a,15,b,63,k===1?4:6,c);l(a,15,120-b,63,3,c);l(b-5,62,b+5,62,6)}}
});
diagram('auto',l=>{l(23,35,47,35,42,[87,97,102]);l(48,35,72,35,42,[174,171,160]);l(73,35,97,35,42,[149,90,50])});
for(let k=0;k<4;k++){
 diagram('d'+k,l=>{
  const wood=[209,143,81],leaf=[118,194,107];
  l(9,60,111,60,3);
  if(k===0)return;
  if(k!==2){
   let x=k===1?26:10,y=k===1?94:61;
   for(let a of [x+6,y-6])l(a,58,a,24,4);
   for(let h of [21,29,41])l(x,h,y,h,6,wood);
  }
  if(k!==1){
   let x=k===2?60:87;
   for(let i=-2;i<=2;i++)l(x+i*4,37,x+i*8,15+3*Math.abs(i),8,leaf);
   for(let h of [37,45,53])l(x-16,h,x+16,h,7,wood);
  }
 });
 diagram('l'+k,l=>{
  l(10,62,110,62,3);
  if(!k)return;
  const glow=k===1?[184,244,255]:[255,200,95];
  if(k===1){l(45,61,45,11,5);l(45,11,81,11,5);l(56,17,79,17,6,glow);}
  else for(const x of k===2?[60]:[32,60,88]){
   let y=k===2?10:31;
   l(x,61,x,y+16,5);l(x,y+4,x,y+15,14,glow);l(x-10,y,x+10,y,4);l(x-9,y+19,x+9,y+19,4);
  }
 });
}
console.log(names.length+' finishes generated');
