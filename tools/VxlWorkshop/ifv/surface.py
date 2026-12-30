from config import *
from atlas_maps import bake_maps,sat,smooth,cv
stencils=['07','FV-07','FV 07','CAUTION','CAUTION  24V','SERVICE','STOW','NO STEP','KEEP CLEAR','LIFT','01','02','03','04','TIE DOWN','24V','LOOSE','TOW','OIL','08','RELEASE','DANGER','6X6','ALL TERRAIN','A7','M-02','AUX','12V','HOT','M1','M2','CHECK','02-7','E-01']
tags=['Access glacis','Nose crossmember','Rear ramp','Locker 2','Crew side','Unit band','Side intake','Front grip','Slew seals','Pack grille','Rear cooling','Paint strap','Inspection','Top fasteners','Rear shutters','Mouth rings','Dome welds','Heat shield','Gun shield','Shoulder plates','Ram assembly','Jaw shoe','Shield joints','Array units','Radome','Wheel tyre','Wheel fasteners','Wheel rim','Tread ','Cab glass','Vision block','Gun hatch','Extinguisher','Face sensor','Traverse boxes','Optical sensor','Case rail','Canvas','Rotor plug','Conduits','Coupler','Tandem lip','Side gate']
def make_block(N,part,lut,plane,aos,aowide,edg,scr,fine,mid,broad,fleck,vn,colors,inks,base,orm,emis,mask,heightmap):
    def block(start):
        sl=slice(start,start+256)
        idx=plane[sl];rec=lut[idx]
        def L(i):return rec[:,:,i]
        I=L(0).astype('uint8');K=L(1).astype('uint8')
        ux=(np.arange(N,dtype='f')[None,:]-L(2))*L(4);vy=(np.arange(start,start+256,dtype='f')[:,None]-L(3))*L(4)
        x,y,z=[L(k)+ux*L(k+3)+vy*L(k+6) for k in (6,7,8)]
        nx,ny,nz=L(15),L(16),L(17)
        ao_sample=aos[sl].astype('f')/255;aw=aowide[sl].astype('f')/255
        smoothao=sat(ao_sample*.75+aw*.25)
        e=edg[sl].astype('f')/255
        scratches=scr[sl].astype('f')/255
        micro,med,macro,rn=[(b[sl].astype('f')-126)/43 for b in [fine,mid,broad,fleck]]
        wb=vn(.184*x+.063*y-.109*z,.168*y+.066*x+.215*z)
        wm=vn(1.44*x-.655*y+.618*z,1.413*y+.944*z)
        drip=vn(5.73*(x+y*.86)+.071*z,.314*z+.015*x)
        streak=vn(13.92*(x-y*.826)+.048*z,.649*z)
        team=(I>=16)&(I<=31)
        pane=((K==30)|(K==31)|(K==5)|(K==3))&(I==105)
        lens=(I==105)|(I==114)|(I==126)
        lamp=(I==112)|(I==113)|(I==115)|(I==116)
        clear=lens|lamp
        rubber=(I==102)|(I==58)|(I==122)
        textile=(I==118)|(I==121)|((K==38)&(I==120))
        wood=I==119
        rolled=(I>=88)&(I<=95)
        steel=(I==100)|(I==101)|(I==103)|(I==104)|((I>=52)&(I<=57))|(I==60)
        paint=team|rolled|(I==106)|(I==117)
        tread=(K>=26)&(K<=29)
        anti=I==117
        interior=(I==62)|(I==61)
        fixed=(I>=109)&(I<=111)
        relief=np.zeros_like(x)
        ink0=np.zeros_like(x);ink1=np.zeros_like(x)
        def stencil(target,which,U,V,w,h,ok):
            good=(abs(U)<w/2)&(abs(V)<h/2)&ok
            if not good.any():return
            t=inks[which];u=((U[good]/w+.5)*t.shape[1]).astype(int);v=((.5-V[good]/h)*t.shape[0]).astype(int)
            target[good]=t[np.clip(v,0,t.shape[0]-1),np.clip(u,0,t.shape[1]-1)]/255.
        sgn=-np.sign(y)
        facing=(ny*y>0)&(abs(ny)>.784)
        # Project factory marks onto the actual inclined or rotated machined surfaces.
        u,v,w=x,y,z
        if part=='Body':
            tangent=(x-19.08)*.7513-(z-9.36)*.66
            stencil(ink0,'07',y+6.213,-tangent+.013,2.664,1.656,(K==1)&(I==90)&(nz>.55))
            stencil(ink0,'TOW',abs(y)-5.056,z-6.741,1.472,.427,(K==2)&(I==92)&(nx>.92)&(y>0))
            stencil(ink0,'FV-07',-y,z-5.326,2.213,.534,(K==3)&(I==94)&(nx<-.938))
            stencil(ink0,'07',(x+9.411)*sgn,z-12.032,1.873,1.344,(K==4)&facing&(I==90))
            stencil(ink0,'24V',(x-2.441)*sgn,z-12.785,1.036,.244,(K==5)&facing&(I==92))
            for t in [-1,1]:
                stencil(ink1,'KEEP CLEAR',-(y-2.701*t),z-10.721,2.856,.369,(K==3)&(I==90)&(nx<-.97))
            stencil(ink0,'LIFT',x-3.437,z-6.072,1.403,.332,(K==43)&(I==91)&facing)
            for pos in (-15.284,-2.221):
                stencil(ink0,'NO STEP',x-pos,12.054-abs(y),2.263,.449,(K==6)&team&(nz>.943))
            stencil(ink1,'TIE DOWN',x+8.821,12.067-abs(y),2.814,.391,(K==6)&team&(nz>.943))
        if part=='Axles':
            axle=np.where(x>3.34,AXLES[0],np.where(x<-9.414,AXLES[2],AXLES[1]))
            wx=x-axle;wz=z-WHEELZ
            rad=np.sqrt(wx*wx+wz*wz)
            phi=np.arctan2(wx*sgn,wz)
            stencil(relief,'ALL TERRAIN',phi*3.316,rad-3.337,3.139,.307,facing&(K==26))
            stencil(relief,'6X6',np.arctan2(-wx*sgn,-wz)*3.36,rad-3.331,1.24,.263,facing&(K==26))
            stencil(ink0,'A7',wx*sgn,wz,1.032,.427,facing&(K==27)&(I==100)&(abs(y)>15.522))
        if part=='Deck':
            stencil(ink0,'SERVICE',sgn*(x+14.096),z-14.296,2.706,.527,(K==7)&facing&(I==91))
            stencil(ink1,'HOT',sgn*(x+12.904),z-17.787,1.412,.362,(K==11)&facing&(I==91))
            stencil(ink0,'E-01',sgn*(x+14.53),z-16.386,.673,.26,(K==33)&facing&(I==107))
            stencil(ink0,'FV 07',x-9.78,12.547-abs(y),1.626,.609,(K==8)&(nz>.89)&anti)
        if part=='Missile':
            d=(x-PIVOT[0])*.8571673+(z-PIVOT[2])*.515038
            h=(z-PIVOT[2])*.8571673-(x-PIVOT[0])*.515038
            stencil(ink0,'07',sgn*(d-4.201),h-.495,1.869,1.298,(K==13)&facing&(I==92))
            stencil(ink1,'CAUTION',sgn*(d-4.21),h+.814,2.123,.34,(K==13)&facing&(I==91))
            stencil(ink0,'LIFT',sgn*d,h-2.094,1.213,.331,(K==12)&facing&team)
            for t in [-1,1]:
                stencil(ink0,'M1' if t==1 else 'M2',6.035-t*y,d+4.187,1.165,.519,(K==14)&(I==91)&(nz>.745))
                stencil(ink1,'KEEP CLEAR',-(y-t*6.035),h,1.965,.26,(K==15)&(I==92)&(d<-7.99))
        if part=='Cannon':
            stencil(ink0,'07',(x+.004)*sgn,z-20.099,1.169,.705,facing&(K==35)&(I==91))
            stencil(ink1,'HOT',(x-10.533)*sgn,z-21.248,.83,.283,(K==19)&facing&(I==93))
            stencil(ink0,'LIFT',y,1.625-x,1.044,.321,(K==32)&(I==91)&(nz>.77))
        if part=='Recovery':
            unit=(HAND-ELBOW)/np.linalg.norm(HAND-ELBOW)
            a=(x-ELBOW[0])*unit[0]+(z-ELBOW[2])*unit[2]
            b=(z-ELBOW[2])*unit[0]-(x-ELBOW[0])*unit[2]
            stencil(ink0,'FV-07',(a-7.192)*sgn,b-.139,3.542,.837,(K==20)&facing&(I==23))
            stencil(ink1,'CAUTION',(a-7.192)*sgn,b+.74,2.333,.336,(K==20)&facing&(I==23))
            for h0 in [-1,1]:
                z0=FORKS[2]+h0*6.478
                stencil(ink0,'08',(x-10.754)*sgn,z-z0,1.146,.546,(K==22)&facing&(I==91))
            stencil(ink0,'SERVICE',-y,2.945-a,2.243,.446,(K==20)&(I==92)&(nz>.81))
        if part=='Special':
            stencil(ink0,'AUX',(x+1.15)*sgn,z-22.773,1.008,.261,facing&(K==24)&(I==91))
        # Surface wear in world coordinates. No scene illumination is baked into the paint.
        vertical=1-np.abs(nz);up=sat(nz);cavity=sat(1.-smoothao)
        lower=smooth((6.79-z+wb*.744+wm*.407)/6.93)
        if part=='Axles':lower=np.full_like(z,.31)
        sub=smooth((3.-z+wb*.613+.131*rn)/2.87)
        scuff=smooth(.56+.277*wm+.41*med+.174*macro+.194*micro)
        run=sat(.34+.59*drip+.386*streak+.149*rn)*vertical
        crust=smooth((.27*macro+.36*med+.196*micro+.203*wm+.289*wb+.172*rn-.15)*1.427)
        edge=e*sat(.796+.517*med+.416*macro+.512*rn+.175*wb)
        hard=.907+tread*.358+steel*.096
        touch=sat(.281*wm+.17*micro+.086*wb+.354*macro+.491*e+.086*rn-.14)
        pepper=smooth((.335*med+.338*micro+.251*macro+.21*wm-.903)*4.353)
        wet=smooth(.36+.49*wm+.224*wb+.128*rn+.184*macro)
        chips=sat((edge-.229)*1.75*hard+scratches*.777+sat((micro+wm*.434-2.153)*2.19)*.488)
        chips=sat(chips*1.21+sat((e-.41)*1.278)*.165)
        spot=smooth((.48*med+.346*macro+.289*rn+.54*e+.236*wm-1.361)*3.22)
        corrosion=smooth(.49*macro+.267*wm+.266*rn+.28*wb+.178*med-.207)
        polished=(.42*e+.198*sat(1.-aw)+.092*scuff)*steel
        if part=='Axles':
            polished=sat(polished+.162*(I==100)*facing+.212*(I==101))
        machine=steel*sat(.17+e*.53+micro*.137+streak*.088)
        chips=sat(chips+polished*.399+scratches*.27+spot*.319+machine*.186)
        chips*=~(textile|rubber|clear|wood|interior)
        chips[fixed|team]*=.598
        chips[paint]*=.831
        chips[steel]*=.861
        chips[(I==59)|(I==61)]*=.226
        primer=sat((e+.043*micro+.236*macro+.227*med+.167*rn+.211*wb-.284)*1.32)*paint*(1-.696*chips)
        rust=sat(.74*corrosion+.291*crust+.234*med-.34)*(.269+.424*e+.426*cavity)*(.322+.538*tread+.171*steel)
        rust*=~(clear|textile|rubber|interior|wood)
        dust=sat((.019+.048*sat(wb+.014)+.21*lower+.104*up+.181*cavity+.073*tread)*(.642+.412*crust+.128*med+.186*macro+.266*scuff))
        dust*=1-.411*chips
        muddy=sat((lower*.74+sub*.32+e*.118+crust*.52+.102*micro+.135*macro+wm*.146-.411)*1.222)*sat(lower*1.499)
        dust[team]*=.73
        dust[clear]*=.072
        dust[interior]*=.139
        muddy[clear|interior]=0
        grease=sat((.326*wm+.213*macro+.155*rn+.193*wb-.337)*1.88)*sat(.94*cavity+.286*tread+.166*vertical+.118*steel)
        runoff=vertical*sat((.743*drip+.26*macro+.26*med+.337*wm-1.09)*1.831)*paint
        salts=smooth(.378+wb*.27+wm*.137+macro*.209+rn*.057)*paint
        if part=='Body':
            # Drips below hinges and locker stops. Work edges stay lighter.
            for U in (-17.82,-13.013,-11.94,-6.861,-5.92,-.937,2.09,4.784,7.408,8.53,13.22,14.298):
                h=12.884 if U<0 else 11.153
                dist=abs(x-U-.044*wm-.019*micro-.031*streak)
                on=smooth((h-z)/.28)*smooth((z-h+2.03+.367*wm)*1.683)
                bleed=smooth(1.-dist/(.108+.104*sat((z-h+1.867)*.75)))*on*facing
                grease=sat(grease+bleed*.624)
        if part=='Axles':
            # The tyre is a moving surface. Radial deposits stay plausible after wheel roll.
            grooves=sat((.71*cavity+.374*macro+.262*wb+.149*wm+.19*med-.053)*1.28)
            rubber_dust=sat(.043+.26*grooves+.133*crust+.087*sat(rad-3.13))
            dust=np.where(rubber,rubber_dust,.028+.114*grooves+.036*crust)
            muddy=np.where(rubber,sat(grooves*.675+.372*crust-.335),.144*grooves)
            grease=sat(.147*grease+.549*wet*steel*cavity+.202*steel*sat(1.54-rad))
            wear_face=sat((rad-4.707)*14.)
            muddy*=1-.69*wear_face
            dust*=1-.41*wear_face
            rust*=.642
        if part=='Recovery':
            at_tip=sat((x-9.873)*.467)*(K==22)
            polished=sat(polished+at_tip*.386)
            grease=sat(grease+.43*steel*cavity*wet)
        if part=='Special':
            dust[(K==25)]*=.516
            chips[(K==25)]*=.287
        # Weave and crosshatch scale are much smaller than a panel. Keep optics clean.
        weave=.53*np.cos(37.54*x+23.17*y-27.12*z)+.47*np.sin(27.62*x-38.81*y+47.281*z)
        grip=.5*np.cos(15.11*(x+y))+.5*np.sin(15.11*(x-y))
        ripple=np.sin((y+.017*wm)*46.71)*.631+np.sin((z+.004*med)*51.213)*.369
        recessed=smooth(.487+.194*wm+.07*med+.072*macro+.084*wb)
        recessed[pane]=sat(.16+.064*wb[pane]+.044*wm[pane]+.061*med[pane]+.019*z[pane])
        ink=sat(ink0+ink1)*sat(.919+.082*med+.097*rn-.786*chips-.117*cavity-.268*pepper)
        # Soot around vents and muzzle, oil smudges near hubs, abraded lower belt.
        burn=np.zeros_like(x)
        if part=='Cannon':burn=sat((x-16.12+.1*wm+.096*rn)*.447)*(K==18)
        if part=='Deck':
            burn=sat((.239*wet+.49*cavity+.152*wm)*((K==10)|(K==11)))
        if part=='Missile':
            burn=sat(.133*wm+.28*wet+.474*cavity)*((K==15)|(K==16))
        rough=np.full_like(x,.55)
        rough[steel]=.414;rough[I==101]=.323;rough[team]=.551;rough[rubber]=.823;rough[textile]=.896
        rough[wood]=.674;rough[fixed]=.535;rough[anti]=.73
        raw=np.full_like(x,.082)
        raw[steel]=.865;raw[rubber|textile|wood]=.006;raw[I==101]=.94
        raw[lens]=.518;raw[lamp]=.178;raw[fixed]=.074;raw[interior]=.037
        raw[I==117]=.022;raw[I==104]=.882;raw[I==111]=.333
        rough=sat(rough+.038*wm+.047*macro+.03*med+.026*micro+.081*run+.136*rust-.238*chips+.192*dust-.105*polished)
        rough=sat(rough-.291*grease-.096*machine+.093*corrosion-.117*runoff-.154*touch*paint+.049*salts+.072*weave*textile+.061*primer+.117*burn+.097*grip*anti)
        rough[lens]=.075+.024*recessed[lens]
        rough[pane]=.108+.038*recessed[pane]
        if part=='Deck':
            # Dried droplets survive outside the three independent wipe arcs.
            gl=(K==30)&lens
            wiper=np.round(y/5.32)*5.32
            radius=np.sqrt((y-wiper-1.28)**2+((x-14.58)*.7513-(z-13.59)*.66-1.884)**2)
            sweep=sat((3.422-radius)*6.)*sat((radius-.876)*7.)
            rough[gl]+=(.131*(1.-sweep)+.049*sat(.4+.27*med+.212*micro+.346*drip))[gl]
            rough[I==126]=.091
        if part=='Special':
            rough[I==52]=sat(.393+.036*macro[I==52]+.022*rn[I==52]+.051*run[I==52])
            raw[I==52]=.654
        rough[lamp]=.14+.039*ripple[lamp]
        rough[textile]=sat(.864+.072*weave[textile]+.039*med[textile])
        rough=rough*(1-ink)+.67*ink
        metal=sat((raw+(1-raw)*chips*.938)*(1-.938*dust)*(1-.854*rust)*(1-.947*ink)*(1-.577*muddy))
        orm[sl,:,0]=cv(255*(.127+.873*(.848*ao_sample+.152*aw)**.835))
        orm[sl,:,1]=cv(255*np.maximum(rough,.077));orm[sl,:,2]=cv(255*metal)
        grain=(.961+.049*wm+.053*wb+.044*macro+.031*med+.024*micro-.057*run+.023*streak)*(.451+.549*L(5))
        grain*=1-.257*runoff-.166*corrosion-.336*grease+.127*machine+.071*weave*textile+.093*grip*anti
        grain*=1-.143*touch*salts-.185*pepper*paint+.027*up*salts-.417*burn
        grain*=1.-.122*rubber-.269*interior
        grain[lens]=.437+.319*recessed[lens]+.124*nx[lens]
        if part=='Axles':
            grain+=.097*relief+.041*sat((rad-4.732)*13.)*rubber
        grain[pane]=.483+.164*recessed[pane]+.024*wb[pane]
        grain[paint]*=.963
        grain[lamp]=.784+.155*ripple[lamp]+.114*recessed[lamp]
        grain[wood]=.866+.077*wm[wood]+.093*vn((y[wood]+z[wood])*28.11,x[wood]*.93+.126*macro[wood])
        for ch in range(3):
            c=colors[I,ch]*grain
            c=c*(1-ink)+ink*np.where(ink1>0,[204,150,73][ch],[213,208,186][ch]).astype('f')
            c=c*(1-.56*primer)+.56*primer*([99,87,71][ch]+wm*5.74)
            c=c*(1-rust)+rust*([109,65,44][ch]+6.94*wm)
            c=c*(1-chips)+chips*([148,144,132][ch]+17*med+6*macro)
            dirt=[148,128,101][ch]+13.44*wb+8.7*med+8.17*micro
            c=c*(1-dust)+dust*dirt
            c=c*(1-muddy*.663)+muddy*.663*([91,74,53][ch]+10*wm+12*rn)
            c*=1-cavity*.256
            c+=lens*recessed*[1,8,12][ch]+lamp*recessed*[15,12,7][ch]
            c[idx==0]=25
            base[sl,:,ch]=cv(c)
            bit=emis[sl,:,ch]
            for id0,rgb in [(112,[216,199,162]),(113,[117,19,5]),(115,[128,142,141]),(116,[138,77,17])]:
                take=I==id0;bit[take]=cv(rgb[ch]*(.833+.144*ripple[take]+.099*recessed[take]))
            if part in ('Special','Recovery'):
                take=(I==114)
                bit[take]=cv([23,67,85][ch]*(.82+.194*ripple[take]))
        mask[sl]=cv(255*team*(1-ink)*(1-chips)*(1-.85*primer)*(1-rust)*(1-dust)**1.85*(1-muddy))
        h=.037*micro+.028*rn+.044*med+.014*streak-.153*scratches-.11*chips+.121*rust+.057*ink+.207*muddy+.038*crust
        h+=.043*pepper*paint-.155*pepper*touch+.024*runoff+.052*machine+.063*primer-.124*spot*paint+.066*corrosion
        h[textile]=.177*weave[textile]+.043*micro[textile]+.036*rn[textile]
        h[anti]+=.19*grip[anti]
        h+=relief*.267
        if part=='Cannon':
            weave_ids=(I==121)
            h[weave_ids]+=.122*weave[weave_ids]
        h[rolled]*=.916
        h[clear|interior|(idx==0)]=0
        h[lamp]=.062*ripple[lamp]
        heightmap[sl]=h
    return block
bake_maps(sys.argv[-1],make_block,stencils,tags,'07')
