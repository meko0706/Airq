"""Check real firmware font widths and render illustrative 200x200 layouts."""
import re
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
FONTROOT = ROOT / '.pio/libdeps/airq/M5GFX/src/lgfx/Fonts'

class Font:
    def __init__(self, path):
        text = path.read_text()
        bits = text.split('Bitmaps[] PROGMEM = {')[1].split('};')[0]
        self.bits = bytes(int(v, 16) for v in re.findall(r'0x([0-9A-Fa-f]{2})', bits))
        glyphs = text.split('Glyphs[] PROGMEM = {')[1].split('};')[0]
        self.glyphs = [tuple(map(int, item)) for item in re.findall(
            r'\{\s*(\d+),\s*(\d+),\s*(\d+),\s*(\d+),\s*(-?\d+),\s*(-?\d+)\s*\}', glyphs)]
        self.ascent = -min(g[5] for g in self.glyphs)
    def width(self, text):
        return sum(self.glyphs[ord(c)-32][3] for c in text)
    def draw(self, image, text, x, y):
        for c in text:
            offset, width, height, advance, dx, dy = self.glyphs[ord(c)-32]
            for row in range(height):
                for col in range(width):
                    index = row*width+col
                    if self.bits[offset+index//8] & (128 >> (index%8)):
                        px, py = x+dx+col, y+self.ascent+dy+row
                        if 0 <= px < 200 and 0 <= py < 200: image.putpixel((px, py), 0)
            x += advance

small = Font(FONTROOT/'Custom/DejaVu12.h')
heading = Font(FONTROOT/'Custom/DejaVu18.h')
large = Font(FONTROOT/'GFXFF/FreeSansBold24pt7b.h')
titles = ['Uebersicht','CO2','Feinstaub','Klima','VOC / NOx','Geraet','WLAN',
          'Cloud','Datum & Zeit','Einstellungen','WLAN einrichten','WLAN verbinden']
for title in titles: assert heading.width(title) <= 188, (title, heading.width(title))
for footer in ['A:Weiter  B:Menue','A:Auswahl  B:Oeffnen','A:Weiter B:Einrichten',
               'A:Weiter B:Zeit sync','A:Auswahl B:Aendern']:
    assert small.width(footer) <= 188, (footer, small.width(footer))
for name, val in [('SCD40 Feuchte','100.0 %'),('SCD40 Temp.','-40.0 C'),
                  ('PM2.5','6553.4 ug/m3'),('Temperatur','-40.0 C'),
                  ('Batterie','4.20 V'),('Quelle','Build / pruefen')]:
    assert small.width(name)+small.width(val)+8 <= 188, (name,val)
assert large.width('23:59') <= 188
assert large.width('65535') <= 188

def page(title, footer='A:Weiter  B:Menue'):
    image = Image.new('L', (200,200), 255)
    heading.draw(image,title,6,4)
    small.draw(image,'16.09.2026  21:10',6,28)
    draw=ImageDraw.Draw(image)
    draw.line((6,46,194,46),fill=0)
    draw.line((6,182,194,182),fill=0)
    small.draw(image,footer,6,186)
    return image

def row(image,y,name,val):
    small.draw(image,name,6,y)
    small.draw(image,val,194-small.width(val),y)

pages=[]
image=page('Uebersicht'); small.draw(image,'CO2 / ppm',6,54); large.draw(image,'775',6,72)
for y,n,v in [(126,'PM2.5','3.1 ug/m3'),(146,'Temperatur','23.4 C'),(166,'Feuchte','46.2 %')]: row(image,y,n,v)
pages.append(image)
image=page('Menue','A:Auswahl  B:Oeffnen')
for i,t in enumerate(titles[:6]): small.draw(image,('> ' if i==0 else '  ')+t,8,55+20*i)
ImageDraw.Draw(image).rectangle((3,53,196,71),outline=0); pages.append(image)
image=page('Feinstaub')
for y,n,v in [(57,'PM1.0','2.2'),(80,'PM2.5','3.1'),(103,'PM4.0','3.6'),(126,'PM10','4.0')]: row(image,y,n,v)
small.draw(image,'Einheit: ug/m3 | SEN55',6,158);pages.append(image)
image=page('Datum & Zeit','A:Weiter B:Zeit sync');large.draw(image,'21:10',6,55)
small.draw(image,'16.09.2026',6,108);row(image,131,'Quelle','Internet')
small.draw(image,'Zuerich | Sommerzeit auto',6,153);pages.append(image)
image=page('Einstellungen','A:Auswahl B:Aendern')
for i,t in enumerate(['> Toene: Aus','  Zeit synchronisieren','  WLAN einrichten']): small.draw(image,t,8,57+i*28)
ImageDraw.Draw(image).rectangle((3,54,196,76),outline=0)
small.draw(image,'A lang: zur Uebersicht',6,156);pages.append(image)
image=page('WLAN','A:Weiter B:Einrichten');small.draw(image,'Verbunden',6,56)
small.draw(image,'SSID: Heimnetz',6,81);row(image,106,'IP','192.168.1.25');row(image,130,'Signal','-52 dBm')
small.draw(image,'Einrichten ueber WLAN-AP',6,159);pages.append(image)
sheet=Image.new('L',(630,420),230)
for i,img in enumerate(pages):sheet.paste(img,(10+(i%3)*210,10+(i//3)*210))
output=ROOT/'artifacts'
output.mkdir(exist_ok=True)
sheet.resize((1260,840),Image.Resampling.NEAREST).save(output/'menu-preview.png')
print('Font-width checks passed; illustrative layout preview generated.')
