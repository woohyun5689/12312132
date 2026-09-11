from pathlib import Path
from shutil import copy2
from PIL import Image, ImageDraw

PROJECT=Path(__file__).resolve().parents[1]
SOURCE=PROJECT.parent/'output'/'robot-animation'
OUT=PROJECT/'Assets'/'MagneticSpearPrototype'/'Resources'/'FoundryRobots'
OUT.mkdir(parents=True,exist_ok=True)
for kind,slug in [('Gunner','gunner'),('Shield','shield'),('Leaper','leaper'),('Reactor','reactor')]:
    copy2(SOURCE/'v3'/f'{slug}-walk-v3.png',OUT/f'{kind}_walk.png')

sheet=Image.open(SOURCE/'robot-sprite-sheet.png').convert('RGBA')
rows=[(0,180,145),(185,380,360),(390,575,565),(580,790,768),(795,1000,951)]
kinds=['Flyer','Gunner','Shield','Leaper','Reactor']
def extract(row,column):
    top,bottom,baseline=rows[row]
    im=sheet.crop((column*192,top,(column+1)*192,bottom))
    mask=Image.new('L',im.size)
    mask.putdata([255 if 32<p[0]<100 and 42<p[1]<110 and 45<p[2]<116 and
                  1<p[1]-p[0]<24 and -2<p[2]-p[1]<15 else 0 for p in im.getdata()])
    ImageDraw.floodfill(mask,(0,0),128)
    alpha=Image.new('L',im.size)
    alpha.putdata([0 if v==128 else 255 for v in mask.getdata()])
    im.putalpha(alpha)
    tile=Image.new('RGBA',(192,192))
    # Ground and airborne art retain a common, measured sole pivot.
    tile.alpha_composite(im,(0,183-(baseline-top)))
    return tile.resize((64,64),Image.Resampling.NEAREST)
for row,kind in enumerate(kinds):
    indices=[4,4,5,7] if kind=='Gunner' else [4,4,6,7] if kind=='Shield' else [4,5,6,7]
    strip=Image.new('RGBA',(256,64))
    for frame,col in enumerate(indices): strip.alpha_composite(extract(row,col),(frame*64,0))
    strip.save(OUT/f'{kind}_attack.png')
    if kind=='Flyer':
        walk=Image.new('RGBA',(256,64))
        for col in range(4): walk.alpha_composite(extract(row,col),(col*64,0))
        walk.save(OUT/'Flyer_walk.png')
print('Prepared 10 point-filtered robot sprite atlases:', OUT)
