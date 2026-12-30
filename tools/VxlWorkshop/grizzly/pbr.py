from config import *
from material_builder import finish
def describe(scene):
    scene['Team paint']='Hull > Allied_Blue, Turret > Allied_Blue, 0 charcoal / 1 blue. Locked gun.'
    scene['Variant']='Grizzly V6   |   GTNK, gtnktur, gtnkbarl + unittem.pal'
    scene['Articulation']='Rest +X, turret yaw around local Z, barrel pitch around -Y. The mounting pin sits inside the trunnion housing.'
owner={'Chassis':'Hull','Deck':'Hull','Turret':'Turret'}
finish('GRIZZLY   /   GTNK   •   06',[('material',None)],(60,67,73),(43,85,149),('Hull','Turret'),owner,describe)
