from pathlib import Path

from PIL import Image, ImageDraw


image = Image.new("RGBA", (256, 256))
draw = ImageDraw.Draw(image)
draw.rounded_rectangle((4, 4, 251, 251), radius=55, fill="#163541")
draw.rounded_rectangle((42, 55, 213, 199), radius=24, fill="#9DEBD5")
draw.rounded_rectangle((57, 70, 198, 184), radius=11, fill="#163541")
draw.rectangle((57, 94, 198, 107), fill="#9DEBD5")
draw.rounded_rectangle((88, 146, 167, 159), radius=6, fill="#9DEBD5")
image.save(Path(__file__).with_name("app.ico"), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (256, 256)])
