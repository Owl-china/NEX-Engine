function createRenderer(canvas) {
  const gl=canvas.getContext('webgl2',{alpha:true,antialias:true,premultipliedAlpha:true,preserveDrawingBuffer:false})
  if(!gl) throw Error('无法启动 WebGL 2。请启用浏览器硬件加速，或打开随附的静态图册。')
  const g=gl
  const shader=(type,body)=>{
    const o=g.createShader(type)
    g.shaderSource(o,'#version 300 es\nprecision highp float;\n'+body)
    g.compileShader(o)
    if(!g.getShaderParameter(o,g.COMPILE_STATUS)) throw Error(g.getShaderInfoLog(o))
    return o
  }
  function program(vert,frag) {
    const h=g.createProgram()
    g.attachShader(h,shader(g.VERTEX_SHADER,vert))
    g.attachShader(h,shader(g.FRAGMENT_SHADER,frag))
    g.linkProgram(h)
    if(!g.getProgramParameter(h,g.LINK_STATUS)) throw Error(g.getProgramInfoLog(h))
    const cache={}
    function loc(id) {return cache[id]??(cache[id]=g.getUniformLocation(h,id))}
    return {use(){g.useProgram(h)}, mat:(id,v)=>g.uniformMatrix4fv(loc(id),false,v),
      vec:(id,v)=>g.uniform3fv(loc(id),v), num:(id,v)=>g.uniform1f(loc(id),v),
      int:(id,v)=>g.uniform1i(loc(id),v)}
  }
  const vflat=`
    layout(location=0) in vec3 position;
    uniform mat4 view,model;
    void main(){gl_Position=view*model*vec4(position,1.);}
  `
  const flat=program(vflat,`uniform vec3 color; out vec4 pixel; void main(){pixel=vec4(color,1.);}`)
  const original=program(`
    layout(location=0) in vec3 position;
    layout(location=1) in vec4 shade;
    uniform mat4 view;
    uniform int paint;
    out vec3 color;
    void main(){
      color=shade.rgb;
      if(shade.a>0.0&&paint>0){
        vec3 ramp=paint==1?vec3(64.,71.,78.):vec3(53.,108.,186.);
        color=shade.a*ramp/190.;
      }
      gl_Position=view*vec4(position,1.);
    }`,`
    in vec3 color;out vec4 pixel;
    void main(){pixel=vec4(color,1.);}
  `)
  const screen=program(`
    out vec2 tc;
    void main(){
      tc=vec2(float((gl_VertexID<<1)&2),float(gl_VertexID&2));
      gl_Position=vec4(tc*2.-1.,0.,1.);
    }`,`
    in vec2 tc;uniform sampler2D compareTex;out vec4 pixel;
    void main(){
      vec2 marks=texture(compareTex,tc).rg;
      if(marks.r+marks.g<.5)discard;
      vec3 col=marks.r>.5?(marks.g>.5?vec3(116.,143.,158.):vec3(245.,164.,76.)):vec3(101.,217.,200.);
      pixel=vec4(col/255.,1.);
    }`)
  const lightBasis=basis(-32,57), sun=lightBasis.dir
  const lvp=mul(projection(true,1,96,112,10,212),look(add([0,15,0],scale(sun,112)),lightBasis))
  const SHADOW=Math.min(2048,g.getParameter(g.MAX_TEXTURE_SIZE))
  const shadowCode=`
    uniform highp sampler2DShadow shadowTex;
    uniform mat4 lightSpace;
    float shadow(vec3 pos,vec3 n){
      vec3 st=(lightSpace*vec4(pos+.029*n,1.)).xyz*.5+.5;
      if(any(lessThan(st,vec3(0.)))||any(greaterThan(st,vec3(1.))))return 1.;
      st.z-=.00023;
      vec2 inv=1./vec2(textureSize(shadowTex,0));
      float acc=0.;
      for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)
        acc+=texture(shadowTex,st+vec3(vec2(float(i),float(j))*inv*1.18,0.));
      return acc/9.;
    }
  `
  const paint=program(`
    layout(location=0) in vec3 position;
    layout(location=1) in vec3 normal;
    layout(location=2) in vec2 uv;
    layout(location=3) in vec4 tangent;
    uniform mat4 view,model;
    out vec3 w,n,t;
    out float signB;
    out vec2 tc;
    void main(){
      w=(model*vec4(position,1.)).xyz;
      n=mat3(model)*normal;t=mat3(model)*tangent.xyz;
      tc=uv;signB=tangent.w;
      gl_Position=view*vec4(w,1.);
    }`,shadowCode+`
    in vec3 w,n,t;in vec2 tc;in float signB;
    out vec4 pixel;
    uniform sampler2D baseTex,blueTex,normTex,ormTex,emTex;
    uniform vec3 eye,dir,sun;
    uniform float ortho,livery,bump,glow,picked,charge;
    uniform int mode;
    const float pi=3.14159265;
    vec3 direct(vec3 N,vec3 V,vec3 L,vec3 base,vec3 f0,float a,float metal,vec3 power) {
      vec3 H=normalize(V+L);
      float nl=max(dot(N,L),.0),nv=max(dot(N,V),.01),nh=max(dot(N,H),.0),vh=max(dot(V,H),.0);
      vec3 f=f0+(1.-f0)*pow(1.-vh,5.);
      float a2=a*a,den=nh*nh*(a2-1.)+1.;
      float d=a2/(pi*den*den);
      float k=(sqrt(a)+1.)*(sqrt(a)+1.)*.125;
      float vis=.25/max((nl*(1.-k)+k)*(nv*(1.-k)+k),.002);
      return ((vec3(1.)-f)*(1.-metal)*base/pi + f*d*vis)*power*nl;
    }
    vec3 reflectRoom(vec3 R,float rough) {
      float sky=smoothstep(-.38,.72,R.y);
      vec3 c=mix(vec3(.29,.275,.255),vec3(1.16,1.29,1.52),sky);
      float pane=max(dot(R,normalize(vec3(-.57,.32,-.75))),0.);
      float rim=max(dot(R,normalize(vec3(.26,.59,.79))),0.);
      c+=(vec3(3.3,3.55,3.68)*pow(pane,mix(12.,1.5,rough))+
          vec3(2.65,2.34,1.98)*pow(rim,mix(9.,1.8,rough)))*(1.-rough*.84);
      return c;
    }
    vec3 tone(vec3 c){
      c=max(c,vec3(0.));
      c=clamp((c*(2.51*c+.03))/(c*(2.43*c+.59)+.14),0.,1.);
      return pow(c,vec3(1./2.2));
    }
    void main(){
      vec3 b0=texture(baseTex,tc).rgb;
      vec3 b1=texture(blueTex,tc).rgb;
      vec3 base=mix(b0,b1,livery);
      vec3 orm=texture(ormTex,tc).rgb;
      vec3 texLight=texture(emTex,tc).rgb;
      vec3 emission=texLight*glow;
      if(charge>=0. && glow>1.){
        // Roll the bright blue shoulders toward ice-white under this viewer's
        // compact film curve. Do not scale the field vehicle's running lights.
        float isCore=clamp((texLight.b-.056)/.097,0.,1.);
        vec3 adapted=vec3(.53*emission.r+.099*emission.b,
                          .38*emission.g+.091*emission.b,emission.b);
        emission=mix(emission,adapted*charge,isCore);
      }
      float ao=mix(.22,1.,orm.r),rough=clamp(orm.g,.18,.97),metal=orm.b;
      vec3 geom=normalize(n);
      vec3 tangent=normalize(t-dot(geom,t)*geom);
      vec3 bitangent=signB*cross(geom,tangent);
      vec3 tn=texture(normTex,tc).xyz*2.-1.;
      tn.xy*=bump;
      vec3 N=normalize(mat3(tangent,bitangent,geom)*tn);
      if(!gl_FrontFacing)N=-N;
      vec3 V=normalize(mix(eye-w,dir,ortho));
      if(mode==1){base=vec3(.243,.297,.348);rough=.58;metal=.09;N=geom;emission=vec3(0.);}
      if(mode==2){
        float mask=smoothstep(.022,.46,length(b1-b0)/max(.027,length(b0)));
        base=mix(vec3(.064,.072,.08),vec3(.97,.391,.076),mask);
        rough=.68;metal=.08;emission=vec3(0.);
      }
      float nv=clamp(dot(N,V),0.,1.);
      vec3 f0=mix(vec3(.041),base,metal);
      vec3 amb=mix(vec3(.38,.337,.303),vec3(.97,1.13,1.32),N.y*.5+.5);
      float contact=.72+.28*smoothstep(-.04,4.7,w.y);
      vec3 acc=amb*base*(1.-metal)*ao*contact*.71;
      vec3 fres=f0+(max(vec3(1.-rough),f0)-f0)*pow(1.-nv,5.);
      acc+=reflectRoom(reflect(-V,N),rough)*fres*(1.-rough*.64)*ao*contact*.52;
      float shade=shadow(w,geom);
      acc+=direct(N,V,sun,base,f0,rough*rough,metal,vec3(4.09,3.83,3.52))*(.12+.88*shade);
      acc+=direct(N,V,normalize(vec3(-.559,.52,-.664)),base,f0,rough*rough,metal,vec3(1.27,1.45,1.71))*ao;
      acc+=direct(N,V,normalize(vec3(.7,.38,-.71)),base,f0,rough*rough,metal,vec3(.73,.82,.9))*ao;
      acc+=emission+picked*vec3(.25,.116,.026)*(.24+pow(1.-nv,1.5));
      pixel=vec4(tone(acc*.95),1.);
    }`)
  const floor=program(`
    uniform mat4 view;
    out vec3 w;
    void main(){
      vec2 q=vec2(float((gl_VertexID<<1)&2),float(gl_VertexID&2))*2.-1.;
      w=vec3(q.x*169.,-.058,q.y*169.);
      gl_Position=view*vec4(w,1.);
    }`,shadowCode+`
    in vec3 w;out vec4 pixel;
    uniform float radius;
    float line(vec2 p,float thick){
      vec2 a=abs(fract(p-.5)-.5)/max(fwidth(p),vec2(.0001));
      return 1.-smoothstep(0.,thick,min(a.x,a.y));
    }
    void main(){
      float r=length(w.xz);
      float fade=1.-smoothstep(33.,100.,r);
      vec2 d=w.xz/vec2(radius,14.2);
      float a=exp(-dot(d,d)*1.3);
      float mask=shadow(w,vec3(0,1,0));
      vec3 surface=mix(vec3(.292,.329,.352),vec3(.21,.251,.279),smoothstep(8.,78.,r));
      surface+=(.024*line(w.xz/5.,1.1)+.035*line(w.xz/25.,1.4))*(1.-smoothstep(40.,70.,r));
      surface*=mix(.52,1.,mask)*(1.-.57*a);
      pixel=vec4(surface*fade,fade);
    }`)
  function texture(unit,value){
    g.activeTexture(g.TEXTURE0+unit)
    g.bindTexture(g.TEXTURE_2D,value)
  }
  const shadowBuffer=g.createFramebuffer(),depth=g.createTexture()
  texture(5,depth)
  g.texImage2D(g.TEXTURE_2D,0,g.DEPTH_COMPONENT24,SHADOW,SHADOW,0,g.DEPTH_COMPONENT,g.UNSIGNED_INT,null)
  for(const [k,v] of [[g.TEXTURE_MIN_FILTER,g.LINEAR],[g.TEXTURE_MAG_FILTER,g.LINEAR],[g.TEXTURE_WRAP_S,g.CLAMP_TO_EDGE],[g.TEXTURE_WRAP_T,g.CLAMP_TO_EDGE],[g.TEXTURE_COMPARE_MODE,g.COMPARE_REF_TO_TEXTURE],[g.TEXTURE_COMPARE_FUNC,g.LEQUAL]])g.texParameteri(g.TEXTURE_2D,k,v)
  g.bindFramebuffer(g.FRAMEBUFFER,shadowBuffer)
  g.framebufferTexture2D(g.FRAMEBUFFER,g.DEPTH_ATTACHMENT,g.TEXTURE_2D,depth,0)
  g.drawBuffers([g.NONE])
  g.readBuffer(g.NONE)
  if(g.checkFramebufferStatus(g.FRAMEBUFFER)!==g.FRAMEBUFFER_COMPLETE)throw Error('阴影缓冲区分配失败')
  g.bindFramebuffer(g.FRAMEBUFFER,null)
  let helper=null,hw=0,hh=0,colorTex,helperDepth
  function resize(){
    const ratio=Math.min(devicePixelRatio,1.75,2440/Math.max(canvas.clientWidth,canvas.clientHeight))
    const w=Math.max(1,Math.round(canvas.clientWidth*ratio))
    const h=Math.max(1,Math.round(canvas.clientHeight*ratio))
    if(canvas.width!==w||canvas.height!==h){canvas.width=w;canvas.height=h}
    hw=w;hh=h
    return w/h
  }
  function target() {
    if(helper&&helper.w===hw&&helper.h===hh){g.bindFramebuffer(g.FRAMEBUFFER,helper.fb);return}
    if(helper){g.deleteFramebuffer(helper.fb);g.deleteTexture(colorTex);g.deleteRenderbuffer(helperDepth)}
    helper={fb:g.createFramebuffer(),w:hw,h:hh}
    colorTex=g.createTexture()
    texture(0,colorTex)
    g.texImage2D(g.TEXTURE_2D,0,g.RGBA8,hw,hh,0,g.RGBA,g.UNSIGNED_BYTE,null)
    for(const k of [g.TEXTURE_MIN_FILTER,g.TEXTURE_MAG_FILTER])g.texParameteri(g.TEXTURE_2D,k,g.NEAREST)
    helperDepth=g.createRenderbuffer()
    g.bindRenderbuffer(g.RENDERBUFFER,helperDepth)
    g.renderbufferStorage(g.RENDERBUFFER,g.DEPTH_COMPONENT24,hw,hh)
    g.bindFramebuffer(g.FRAMEBUFFER,helper.fb)
    g.framebufferTexture2D(g.FRAMEBUFFER,g.COLOR_ATTACHMENT0,g.TEXTURE_2D,colorTex,0)
    g.framebufferRenderbuffer(g.FRAMEBUFFER,g.DEPTH_ATTACHMENT,g.RENDERBUFFER,helperDepth)
    if(g.checkFramebufferStatus(g.FRAMEBUFFER)!==g.FRAMEBUFFER_COMPLETE)throw Error('对照缓冲区分配失败')
  }
  async function unpack(s) {
    const binary=atob(s),data=new Uint8Array(binary.length)
    for(let i=0;i<data.length;i++)data[i]=binary.charCodeAt(i)
    const stream=new Blob([data]).stream().pipeThrough(new DecompressionStream('gzip'))
    return await new Response(stream).arrayBuffer()
  }
  function bindData(kind,bytes){
    const buf=g.createBuffer()
    g.bindBuffer(kind,buf)
    g.bufferData(kind,bytes,g.STATIC_DRAW)
    return buf
  }
  async function loadModel(a) {
    if(a.ready)return
    const ext=g.getExtension('EXT_texture_filter_anisotropic')
    a.images={}
    for(const [k,v] of Object.entries(a.tex)){
      const pic=new Image()
      pic.src='data:image/png;base64,'+v
      await pic.decode()
      const t=g.createTexture()
      texture(0,t)
      const kind=(k.endsWith('_BaseColor')||k.endsWith('_Emission'))?g.SRGB8_ALPHA8:g.RGBA8
      g.pixelStorei(g.UNPACK_COLORSPACE_CONVERSION_WEBGL,g.NONE)
      g.texImage2D(g.TEXTURE_2D,0,kind,g.RGBA,g.UNSIGNED_BYTE,pic)
      g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MIN_FILTER,g.LINEAR_MIPMAP_LINEAR)
      g.texParameteri(g.TEXTURE_2D,g.TEXTURE_MAG_FILTER,g.LINEAR)
      if(ext)g.texParameterf(g.TEXTURE_2D,ext.TEXTURE_MAX_ANISOTROPY_EXT,Math.min(8,g.getParameter(ext.MAX_TEXTURE_MAX_ANISOTROPY_EXT)))
      g.generateMipmap(g.TEXTURE_2D)
      a.images[k]=t
      delete a.tex[k]
    }
    let index=0
    for(const [key,p] of Object.entries(a.meshes)){
      p.index=++index;p.key=key;p.points=boundsPoints(p)
      const bytes=await unpack(p.data)
      if(bytes.byteLength!==p.n*48+p.ix*4)throw Error('模型数据长度异常')
      p.vao=g.createVertexArray()
      g.bindVertexArray(p.vao)
      bindData(g.ARRAY_BUFFER,new Uint8Array(bytes,0,p.n*48))
      bindData(g.ELEMENT_ARRAY_BUFFER,new Uint32Array(bytes,p.n*48))
      for(const [i,size,off] of [[0,3,0],[1,3,12],[2,2,24],[3,4,32]]){
        g.enableVertexAttribArray(i)
        g.vertexAttribPointer(i,size,g.FLOAT,false,0,p.n*off)
      }
      delete p.data
    }
    a.vox=[]
    for (const [role,s] of Object.entries(a.reference)){
      const raw=await unpack(s)
      const vao=g.createVertexArray()
      g.bindVertexArray(vao)
      bindData(g.ARRAY_BUFFER,new Float32Array(raw))
      g.enableVertexAttribArray(0)
      g.vertexAttribPointer(0,3,g.FLOAT,false,0,0)
      const n=raw.byteLength/16
      g.enableVertexAttribArray(1)
      g.vertexAttribPointer(1,4,g.UNSIGNED_BYTE,true,0,n*12)
      a.vox.push({role,vao,n})
    }
    g.bindVertexArray(null)
    a.ready=true
  }
  function clear(){
    g.colorMask(true,true,true,true)
    g.depthMask(true)
    g.clearColor(0,0,0,0)
    g.clear(g.COLOR_BUFFER_BIT|g.DEPTH_BUFFER_BIT)
  }
  function each(m,p){
    m.mat('model',p.world)
    g.bindVertexArray(p.vao)
    g.drawElements(g.TRIANGLES,p.ix,g.UNSIGNED_INT,0)
  }
  function cast(parts){
    g.bindFramebuffer(g.FRAMEBUFFER,shadowBuffer)
    g.viewport(0,0,SHADOW,SHADOW)
    g.enable(g.DEPTH_TEST)
    g.clear(g.DEPTH_BUFFER_BIT)
    flat.use()
    flat.mat('view',lvp)
    g.enable(g.POLYGON_OFFSET_FILL)
    g.polygonOffset(1.35,1.7)
    for(const p of parts)each(flat,p)
    g.disable(g.POLYGON_OFFSET_FILL)
    g.bindFramebuffer(g.FRAMEBUFFER,null)
  }
  function silhouette(a,view,roles,parts,scan){
    target()
    clear()
    g.disable(g.DEPTH_TEST)
    flat.use()
    flat.mat('view',view)
    flat.mat('model',ident())
    flat.vec('color',[1,1,1])
    g.colorMask(true,false,false,false)
    for(const p of a.vox) if(roles.includes(p.role)){
      g.bindVertexArray(p.vao)
      g.drawArrays(g.TRIANGLES,0,p.n)
    }
    g.colorMask(false,true,false,false)
    for(const p of parts)each(flat,p)
    if(scan){
      const bytes=new Uint8Array(hw*hh*4)
      g.readPixels(0,0,hw,hh,g.RGBA,g.UNSIGNED_BYTE,bytes)
      let hits=0,total=0,edge=false
      for(let i=0;i<bytes.length;i+=4){
        if(!bytes[i]&&!bytes[i+1])continue
        total++
        if(bytes[i]&&bytes[i+1])hits++
        if(i<hw*4||i>=bytes.length-4*hw||i%(4*hw)===0||i%(4*hw)===4*hw-4)edge=true
      }
      $('percent').textContent=edge||!total?'请缩小至完整轮廓':(100*hits/total).toFixed(2)+'%'
    }
    g.bindFramebuffer(g.FRAMEBUFFER,null)
    clear()
    g.bindVertexArray(null)
    screen.use()
    texture(0,colorTex)
    screen.int('compareTex',0)
    g.drawArrays(g.TRIANGLES,0,3)
    g.enable(g.DEPTH_TEST)
  }
  function pick(parts,view,x,y) {
    target()
    g.viewport(0,0,hw,hh)
    clear()
    g.enable(g.DEPTH_TEST)
    g.disable(g.DITHER)
    flat.use();flat.mat('view',view)
    for(const p of parts){
      flat.vec('color',[p.index/255,0,0])
      each(flat,p)
    }
    const pix=new Uint8Array(4)
    g.readPixels(clamp(Math.floor(x*hw),0,hw-1),clamp(Math.floor((1-y)*hh),0,hh-1),1,1,g.RGBA,g.UNSIGNED_BYTE,pix)
    g.enable(g.DITHER)
    g.bindFramebuffer(g.FRAMEBUFFER,null)
    return parts.find(p=>p.index===pix[0])
  }
  function display(a,parts,camera,s,shadowChanged,scan){
    const {view,eye,dir,ortho}=camera
    if((s.mode!==3||s.split)&&shadowChanged)cast(parts)
    g.viewport(0,0,hw,hh)
    if(s.mode===3&&!s.split){silhouette(a,view,s.refRoles,parts,scan);return}
    clear()
    g.enable(g.DEPTH_TEST)
    texture(5,depth)
    if(eye[1]>0&&s.roles.includes('Hull')&&!ortho){
      g.bindVertexArray(null)
      floor.use()
      floor.mat('view',view)
      floor.mat('lightSpace',lvp)
      floor.int('shadowTex',5)
      floor.num('radius',s.unit==='grizzly'?25:21)
      g.drawArrays(g.TRIANGLES,0,3)
    }
    paint.use()
    paint.mat('view',view)
    paint.mat('lightSpace',lvp)
    paint.vec('eye',eye);paint.vec('dir',dir);paint.vec('sun',sun)
    paint.num('ortho',ortho?1:0)
    paint.num('livery',s.mode===3?(s.sourcePaint===2?1:0):s.blue)
    paint.int('mode',s.mode)
    paint.num('charge',a.head==='c062'?(s.pose.energy??100)/100:-1)
    const ids=['baseTex','blueTex','normTex','ormTex','emTex','shadowTex']
    ids.forEach((name,i)=>paint.int(name,i))
    let active
    for(const p of parts){
      if(p.atlas!==active){
        active=p.atlas
        const r=a.mat[active]
        r.textures.forEach((key,i)=>texture(i,a.images[key]))
        paint.num('bump',r.scale);paint.num('glow',r.glow)
      }
      paint.num('picked',p===s.selected?1:0)
      each(paint,p)
    }
    if(s.split&&s.mode===3){
      g.enable(g.SCISSOR_TEST)
      g.scissor(0,0,Math.round(hw*s.cut/100),hh)
      clear()
      original.use()
      original.mat('view',view)
      original.int('paint',s.sourcePaint)
      for(const p of a.vox)if(s.refRoles.includes(p.role)){
        g.bindVertexArray(p.vao)
        g.drawArrays(g.TRIANGLES,0,p.n)
      }
      g.disable(g.SCISSOR_TEST)
    }
    g.bindVertexArray(null)
  }
  return {loadModel,resize,display,pick}
}
