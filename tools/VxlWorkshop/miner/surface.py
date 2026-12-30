"""Material layers specific to the mineral-handling machine. No light or directional
reflection is painted into the colour map. Each chip also modifies roughness,
exposed metal, normal height and (where appropriate) the livery mask."""
from config import *
from atlas_maps import bake_maps,sat,smooth,cv
tags=['Pack | Crest','Pack | Cheek','Pack | Slope','Skip | Doors','Skip | Side ribs',
      'Arm | Cheek','Arm | Yoke','Roll | Rim','Wheel | Dish','Track | Shoe',
      'Halo | Node','Carrier | Pivot','Skip | Body','Skip | Liners','Skip | Bridge',
      'Chassis | Transom','Cab | Brow','Cab | Roof','Track | Guard','Pack | Catwalk',
      'Axle | Swing','Skip | Rail','Lift |','Rod |','Cab | Sensor','Cab | Reactor','Cab | Field bus',
      'Cab | Field ball','Cab | Shutter guides']
stencils=['M-03','03','03-271','CAUTION','OIL','01','02','03A','LIFT','NO STEP','AUX','MAX','24V','C-3','12t']

def make_block(N,part,lut,plane,aos,aowide,edg,scr,fine,mid,broad,fleck,vn,colors,inks,base,orm,emis,mask,heightmap):
    def block(start):
        sl=slice(start,start+256)
        idx=plane[sl];rec=lut[idx]
        def L(i):return rec[:,:,i]
        I=L(0).astype('uint8');K=L(1).astype('uint8')
        ux=(np.arange(N,dtype='f')[None,:]-L(2))*L(4)
        vy=(np.arange(start,start+256,dtype='f')[:,None]-L(3))*L(4)
        x,y,z=[L(k)+ux*L(k+3)+vy*L(k+6) for k in (6,7,8)]
        nx,ny,nz=L(15),L(16),L(17)
        p,delta=frames['Hull']
        u,v,w=[(a-float(origin))/float(step)for a,origin,step in zip((x,y,z),p,delta)]
        a=aos[sl].astype('f')/255;aw=aowide[sl].astype('f')/255
        cavity=sat(1.-(.732*a+.268*aw))
        e=edg[sl].astype('f')/255
        sc=scr[sl].astype('f')/255
        micro,medium,macro,grit=[(b[sl].astype('f')-126)/43 for b in (fine,mid,broad,fleck)]
        # Independent long scales in world space hold across UV seams and cylinders.
        wb=vn(.17*x+.078*y-.112*z,.149*y+.063*x+.185*z)
        wm=vn(1.535*x-.513*y+.534*z,1.38*y+.644*z)
        drips=vn(5.239*(x+y*.818)+.043*z,.286*z+.018*x)
        streak=vn(12.813*(x-y*.84)+.071*z,.565*z)
        vertical=1.-abs(nz);up=sat(nz)
        team=(I==23)|(I==26)|(I==28)
        rubber=(I==102)|(I==58)
        steel=(I==100)|(I==101)|(I==55)|(I==60)|(I==56)|(I==104)|(I==144)
        rolled=(I>=88)&(I<=95)
        hopper=(I>=130)&(I<=134)
        paint=team|rolled|hopper|(I==111)|(I==117)
        rawpan=(I==133)|(I==134)
        badge=(I>=122)&(I<=125)
        glass=(I==140)|(I==141)|(I==148)
        lens=(I==105)|(I==114)
        lamp=(I==112)|(I==113)|(I==115)|(I==116)|(I==145)|(I==146)|(I==147)
        ceramic=(I==142)|(I==143)
        dark=I==62
        protected=glass|lens|lamp|dark
        tread=(K==10)|(K==9)|(K==21)
        cutter=K==8
        wet=smooth(.443+.457*wm+.237*wb+.233*grit+.135*macro)
        lower=smooth((8.421-z+.82*wb+.43*wm)/8.42)
        sub=smooth((3.91-z+.502*wb+.201*macro)/3.937)
        run=sat(.232+.527*drips+.382*streak+.167*grit)*vertical
        salts=smooth(.327+.281*wb+.178*wm+.097*macro+.082*grit)*paint
        scuff=sat(.495+wm*.333+.174*grit+.401*macro+.188*micro)
        grit_patch=smooth((.351*macro+.37*medium+.195*micro+.232*wm+.292*wb+.151*grit-.197)*1.432)
        oxide=smooth(.441*macro+.289*wm+.226*grit+.306*wb+.221*medium-.163)
        pit=smooth((.34*medium+.316*micro+.249*macro+.221*wm-.893)*4.467)
        edge=e*sat(.807+.508*medium+.423*macro+.476*grit+.171*wb)
        touch=sat(.303*wm+.179*micro+.077*wb+.353*macro+.542*e+.087*grit-.21)
        # Manganese wear follows ore travel inside the three buckets, the tip
        # radius of each tooth and the tangent of the contact patch.
        scour=np.zeros_like(w)
        dustload=np.zeros_like(w)
        slip=np.zeros_like(w)
        if part=='Hopper':
            scour=rawpan*sat(.59+.256*vn(31.41*y+.121*z,.318*x+.307*z)+.29*wm+.088*micro)
            slip=rawpan*sat(.56+.442*vn(7.437*y+.042*z,.432*x-.134*z)+.307*grit)
            dustload=hopper*sat((.077+.139*up+.261*cavity+.159*rawpan)*(.873+.427*grit_patch+.195*macro))
        if part=='Mill':
            radial=np.sqrt((u-54.015)**2+(w-5.795)**2)
            scour=smooth((radial-3.277)*1.771)*cutter
            dustload=sat(.116+.24*cutter+.127*lower)*(.723+.227*wm+.35*grit_patch)
        if part=='Tracks':
            scour=(K==10)*sat(.302+.59*e+.329*sub+.203*micro)
            dustload=sat(.066+.133*lower+.183*cavity+.092*grit_patch)
        grease=sat((.313*wm+.257*macro+.137*grit+.169*wb-.302)*1.737)*sat(.904*cavity+.251*tread+.182*vertical+.181*steel)
        grease=sat(grease+.339*wet*(tread|cutter|(K==23)|(K==24)|(K==12))*cavity)
        polished=steel*sat(.406*e+.185*(1.-aw)+.108*scuff+.337*scour+.455*(I==144))
        chips=sat((edge-.19)*1.879+sc*.816+sat((micro+wm*.511-2.154)*2.171)*.531)
        chipspot=smooth((.49*medium+.308*macro+.331*grit+.613*e+.258*wm-1.417)*3.932)
        chips=sat(chips*1.134+e*.086+polished*.404+chipspot*.338+.492*scour+.179*slip)
        chips*=~(protected|rubber)
        chips[team]*=.579;chips[badge|ceramic]*=.154;chips[I==144]=.057
        primer=sat((e+.053*micro+.217*macro+.234*medium+.162*grit+.231*wb-.28)*1.362)*paint*(1.-.697*chips)
        rust=sat(.802*oxide+.228*grit_patch+.234*medium-.398)*(.217+.502*e+.499*cavity)*(.328+.418*tread+.318*hopper+.21*steel)
        rust*=~(protected|ceramic|rubber|badge|(I==144))
        rust*=1.-.66*scour
        dust=sat((.025+.051*sat(wb+.071)+.231*lower+.096*up+.167*cavity+.088*tread+dustload)*(.674+.383*grit_patch+.15*medium+.19*macro+.223*scuff))
        dust*=1.-.412*chips
        dust[team|badge]*=.626;dust[ceramic]*=.512;dust[protected]*=.071;dust[I==144]*=.24
        muddy=sat((lower*.585+sub*.297+e*.134+grit_patch*.454+.119*micro+.116*macro+.198*wm-.394)*1.24)*sat(lower*1.682)
        muddy[protected|ceramic]=0
        runoff=vertical*sat((.732*drips+.263*macro+.273*medium+.33*wm-1.126)*1.761)*paint

        sgn=-np.sign(y);facing=(ny*y>0)&(abs(ny)>.8)
        ink0=np.zeros_like(w);ink1=np.zeros_like(w);black=np.zeros_like(w)
        def stencil(target,which,U,V,width,height,ok):
            good=(abs(U)<width/2)&(abs(V)<height/2)&ok
            if not good.any():return
            t=inks[which];xx=((U[good]/width+.5)*t.shape[1]).astype(int);yy=((.5-V[good]/height)*t.shape[0]).astype(int)
            target[good]=t[np.clip(yy,0,t.shape[0]-1),np.clip(xx,0,t.shape[1]-1)]/255.
        if part=='Frame':
            ok=(K==1)&facing
            stencil(ink0,'M-03',(u-25.519)*sgn,w-13.424,2.304,.718,ok&(I==26))
            stencil(ink0,'03-271',(u-25.619)*sgn,w-16.216,1.886,.344,ok&(I==23))
            stencil(ink1,'LIFT',(u-8.12)*sgn,w-13.145,1.403,.37,(K==12)&facing&(I==94))
            # White witness lines at the shoulder follow the original team zone.
            line=(u>20.82)&(u<21.71)&((u<21.152)|(u>21.432))&(w>12.111)&(w<13.851)&ok&(I==23)
            ink0[line]=.83
            stencil(ink1,'NO STEP',(u-22.86)*sgn,w-10.496,1.902,.258,(K==20)&facing&(I==91))
        if part=='Mill':
            along=(u-47.876)*.867-(w-9.407)*.498
            span=(u-47.876)*.498+(w-9.407)*.867
            ok=facing&(K==6)&(I==91)&(abs(span)<.487)&(abs(along)<2.263)
            band=smooth(.5+3.737*np.sin(6.229*along-4.613*span))
            black[ok]=1.-band[ok];ink1[ok]=band[ok]
            stencil(ink0,'C-3',(u-41.655)*sgn,w-12.104,1.389,.372,facing&(K==6)&(I==100))
        if part=='Hopper':
            for k,cy in enumerate((6.209,14.5,22.791)):
                ok=(K==4)&(nx<-.831)&(I==130)
                stencil(ink0,['03','02','01'][k],cy-v,w-19.068,2.63,2.231,ok)
                stencil(ink1,'CAUTION',cy-v,w-23.966,3.217,.407,ok)
                hazard=(K==4)&(I==132)&(nx<-.853)&(abs(w-25.855)<.273)&(abs(cy-v)<3.233)
                hatch=smooth(.5+4.04*np.sin((cy-v)*5.51-w*4.016))
                black[hazard]=hatch[hazard];ink1[hazard]=1.-hatch[hazard]
            stencil(ink0,'MAX',(u-12.232)*sgn,w-22.617,1.888,.652,facing&(K==5)&(I==131))
            # Sediment washed out of the corners, no directional light in this mask.
            for edge_x in (1.438,4.432,8.998,13.345):
                runoff+=sat(1-abs(u-edge_x+.079*wm+.04*grit)/.264)*sat((25.76-w)/7.)*hopper*vertical*.317
        if part=='Cab':
            stencil(ink0,'24V',v-14.17,w-12.883,1.116,.23,(K==25)&(nx>.9)&(I==94))
        if part=='Ring':
            for s in (-1,1):
                stencil(ink0,'AUX',v-14.38,w-6.911,2.173,.46,(nx*s>.9)&(I==93))
        ink=sat(ink0+ink1+black)*sat(.951+.079*medium+.083*grit-.714*chips-.091*cavity-.21*pit)
        grip=.523*np.cos(34.821*x+21.119*y-26.974*z)+.488*np.sin(27.598*x-29.713*y+45.77*z)
        ripple=np.sin((y+.017*wm)*46.74)*.663+np.sin((z+.004*medium)*51.274)*.337
        recessed=sat(.441+.352*np.sin(10.37*z+.113*wm)+.223*np.cos(6.922*y))
        rough=np.full_like(w,.565);rough[steel]=.413;rough[I==101]=.322;rough[team]=.528
        rough[rubber]=.807;rough[badge]=.391;rough[I==117]=.703;rough[ceramic]=.391
        raw=np.full_like(w,.073);raw[steel]=.842;raw[rubber|dark]=.006;raw[I==101]=.931
        raw[lens]=.511;raw[lamp]=.158;raw[badge]=.495;raw[ceramic]=.173
        raw[I==142]=.68;raw[I==104]=.916;raw[I==144]=.943;raw[rawpan]=.438
        rough=sat(rough+.042*wm+.052*macro+.035*medium+.021*micro+.065*run+.153*rust-.231*chips+.205*dust-.114*polished)
        rough=sat(rough-.264*grease+.087*oxide-.123*runoff-.113*touch*paint+.042*salts+.043*primer+.097*grip*(I==117))
        film=sat(.371*cavity+.166*grit_patch+.143*run+.111*sc)
        rough[lens]=.084+.023*recessed[lens]
        rough[lamp]=.172+.039*ripple[lamp]
        if part=='Cab':
            # Accumulation follows the infill and mullions. Twin wipers sweep
            # the forward lights at the base of the compound windscreen.
            sweep_radius=np.hypot((u-49.24)*1.49,(w-17.1)*.74)
            wiped=(1.-smooth((sweep_radius-3.14)*1.681))*smooth((u-49.21)*2.071)*smooth((20.361-w)*2)
            deposit=sat(.041+.065*grit_patch+.169*e+.031*run+.064*macro+.069*vertical*streak+.241*film)
            dirt=sat(deposit*sat(.718+.599*cavity+.728*e+.062*medium)*(1.-.82*wiped))
            dust[glass]=.46*dirt[glass]
            film[glass]=sat(film[glass]+.657*dirt[glass])
        rough[glass]=.09+.243*film[glass]+.119*e[glass]
        rough[I==144]=.212+.066*film[I==144]
        # Deep-blue laminated canopy. Only tint varies in the material, with
        # specular highlights supplied by the stage lights and the yard.
        raw[glass]=.483
        rough=rough*(1.-ink)+.65*ink
        metal=sat((raw+(1-raw)*chips*.949)*(1-.916*dust)*(1-.832*rust)*(1-.95*ink)*(1-.511*muddy))
        orm[sl,:,0]=cv(255*(.142+.858*(.821*a+.179*aw)**.851))
        orm[sl,:,1]=cv(255*np.maximum(rough,.074));orm[sl,:,2]=cv(255*metal)
        grain=(.958+.047*wm+.058*wb+.041*macro+.034*medium+.027*micro-.061*run+.023*streak)*(.443+.557*L(5))
        grain*=1-.249*runoff-.155*oxide-.337*grease+.11*polished+.097*grip*(I==117)
        grain*=1.-.124*touch*salts-.217*pit*paint+.033*up*salts-.127*rubber-.24*dark
        grain[lens]=.478+.352*recessed[lens]+.197*nx[lens]
        grain[paint]*=.967
        grain[lamp]=.801+.156*ripple[lamp]+.116*recessed[lamp]
        grain[glass]=.663+.228*sat((w[glass]-10.79)/12.4)+.124*film[glass]+.033*wm[glass]
        for ch in range(3):
            c=colors[I,ch]*grain
            c=c*(1-ink)+ink*np.where(black>.45,[36,34,29][ch],np.where(ink1>.01,[217,157,59][ch],[230,224,204][ch])).astype('f')
            c=c*(1-.54*primer)+.54*primer*([112,91,69][ch]+wm*5.37)
            c=c*(1-rust)+rust*([115,69,43][ch]+7.54*wm)
            c=c*(1-chips)+chips*([149,145,135][ch]+16*medium+7*macro)
            c=c*(1-dust)+dust*([151,129,98][ch]+13.14*wb+9.08*medium+8.04*micro)
            c=c*(1-muddy*.682)+muddy*.682*([92,73,52][ch]+10*wm+13*grit)
            c*=1.-cavity*.248
            c+=lens*recessed*[1,8,12][ch]+lamp*recessed*[15,12,7][ch]
            c[idx==0]=25;base[sl,:,ch]=cv(c)
            bit=emis[sl,:,ch]
            for id0,rgb in [(112,[231,212,169]),(113,[126,21,9]),(115,[182,198,223]),
                            (116,[151,79,21]),(145,[73,178,241]),(146,[43,173,251]),(147,[146,218,255])]:
                take=I==id0;bit[take]=cv(rgb[ch]*(.811+.137*ripple[take]+.091*recessed[take]))

        mask[sl]=cv(255*team*(1-ink)*(1-chips)*(1-.81*primer)*(1-rust)*(1-dust)**1.87*(1-muddy))
        h=.031*micro+.023*grit+.04*medium+.017*streak-.161*sc-.114*chips+.13*rust+.049*ink+.182*muddy+.044*grit_patch
        h+=.052*pit*paint-.143*pit*touch+.03*runoff+.059*polished+.061*primer-.139*chipspot*paint+.063*oxide
        h+=(I==117)*.194*grip-.116*slip
        h[protected|(idx==0)]=0.;h[lamp]=.054*ripple[lamp]
        h[glass]=.003*grit[glass]+.014*film[glass]
        if chrono and part=='Cab':
            from field import build_field
            build_field(I,K,(u,v,w),(nx,ny,nz),base[sl],orm[sl],emis[sl],h)
        heightmap[sl]=h
    return block
bake_maps(sys.argv[-1],make_block,stencils,tags,'03')
