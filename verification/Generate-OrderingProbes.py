"""Generate synthetic probe v3 XML sources only; never launch a native executable."""
import argparse
from itertools import combinations
from pathlib import Path
import xml.etree.ElementTree as ET


def q(value):
    return '"' + value.replace('\\', '\\\\').replace('"', '\\"') + '"'


class Page:
    def __init__(self, title):
        self.root = ET.Element('Page')
        ET.SubElement(self.root, 'Version').text = '200'
        ET.SubElement(self.root, 'ParamType').text = '1'
        self.commands = ET.SubElement(self.root, 'Command')
        self.obj('BoxNew', 'background', '', PR_WIDTH=640, PR_HEIGHT=480, PR_COLOR=0, PR_PRIORITY=-10000)
        self.obj('Caption', 'heading', '', PR_LEFT=8, PR_TOP=8, PR_TEXT=q(title), PR_FONTHEIGHT=18, PR_FONTCOLOR=0xffffff, PR_PRIORITY=10000)

    def add(self, kind, **fields):
        item = ET.SubElement(self.commands, 'Item', Command=kind, NotUpdate='0' if kind in ('Wait', 'Flip') else '1')
        for name, value in fields.items():
            ET.SubElement(item, name).text = str(value)

    def obj(self, kind, name, parent, **fields):
        self.add(kind, PR_NAME=q(name), PR_PARENT=q(parent), **fields)

    def wait(self, ms):
        self.add('Wait', Calc='TRUE', Time=ms, StopEvent='FALSE')

    def cell(self, index, label, columns=4):
        width = 632 // columns
        name = f'cell_{index:02}'
        self.obj('BoxNew', name, '', PR_LEFT=8 + index % columns * width, PR_TOP=48 + index // columns * 140,
                 PR_WIDTH=width - 8, PR_HEIGHT=130, PR_COLOR=0x202020, PR_PRIORITY=100 + index)
        self.obj('Caption', f'label_{index:02}', name, PR_LEFT=2, PR_TOP=2, PR_TEXT=q(label), PR_FONTHEIGHT=13,
                 PR_FONTCOLOR=0xffffff, PR_PRIORITY=1000)
        return name

    def color(self, kind, name, parent, green, explicit=False):
        fields = dict(PR_LEFT=8, PR_TOP=28)
        color = 0x00ff00 if green else 0x0000ff
        if explicit:
            fields['PR_PRIORITY'] = 0
        if kind == 'BoxNew':
            fields.update(PR_WIDTH=128, PR_HEIGHT=72, PR_COLOR=color)
        elif kind == 'ImgNew':
            fields['PR_SOURCE'] = q('z-green.gal' if green else 'z-red.gal')
        else:
            fields.update(PR_TEXT=q('MMMM'), PR_FONTHEIGHT=42, PR_FONTNAME=q('Arial'), PR_FONTCOLOR=color)
            if kind == 'Menu':
                fields.update(PR_ROWCOUNT=1, PR_COLOR=color, PR_AUTOSCRAP='FALSE', PR_IGNOREMOUSE='TRUE', PR_HANDLEKEY='FALSE')
        self.obj(kind, name, parent, **fields)

    def write(self, output, name):
        self.add('Terminate')
        ET.indent(self.root)
        ET.ElementTree(self.root).write(output / (name + '.lsc'), encoding='utf-8', xml_declaration=True)


def generate(output):
    output.mkdir(parents=True, exist_ok=True)
    page = Page('Z1 CLASSES: green belongs above red; captions show green MMMM')
    kinds = ['BoxNew', 'ImgNew', 'Caption', 'Menu']
    short = dict(zip(kinds, ['Box', 'Img', 'Cap', 'Menu']))
    for pair, (left, right) in enumerate(combinations(kinds, 2)):
        for reverse in (0, 1):
            index = pair * 2 + reverse
            first, second = (right, left) if reverse else (left, right)
            parent = page.cell(index, f'z={short[first]} a={short[second]}')
            page.color(first, f'c{index:02}_z', parent, True)
            page.color(second, f'c{index:02}_a', parent, False, explicit=bool(reverse))
    page.wait(5000)
    page.write(output, 'z-order-classes')

    page = Page('Z2 NAMES: all eight cells should show GREEN (byte order)')
    pairs = [('z', 'a', 'z > a'), ('a', 'Z', 'a > Z (case)'), ('a', '_', 'a > _'), ('_', 'Z', '_ > Z'),
             ('悪', '愛', 'KANJI: aku > ai'), ('ア', 'あ', 'KATA > HIRA'), ('aa', 'a', 'aa > a'), ('sample_image', 'our_image', 'sample > our')]
    for i, (top, bottom, label) in enumerate(pairs):
        parent = page.cell(i, label)
        page.color('ImgNew', f'n{i}_{top}', parent, True)
        page.color('ImgNew', f'n{i}_{bottom}', parent, False)
    page.wait(5000)
    page.write(output, 'z-order-names')

    page = Page('Z3 PHASE A: GREEN / GREEN / GREEN; next delete+recreate and priority')
    for i, label in enumerate(['RECREATE', 'PRIORITY', 'PARENT TREE']):
        parent = page.cell(i, label, columns=3)
        if i < 2:
            page.color('ImgNew', f'd{i}_z', parent, True)
            page.color('ImgNew', f'd{i}_a', parent, False)
        else:
            page.obj('BoxNew', 'tree_z', parent, PR_LEFT=8, PR_TOP=28, PR_WIDTH=128, PR_HEIGHT=72, PR_COLOR=0x00ff00)
            page.obj('BoxNew', 'tree_a', parent, PR_LEFT=8, PR_TOP=28, PR_WIDTH=128, PR_HEIGHT=72, PR_COLOR=0x0000ff)
            page.obj('BoxNew', 'tree_child_zz', 'tree_a', PR_WIDTH=128, PR_HEIGHT=72, PR_COLOR=0x0000ff, PR_PRIORITY=9999)
    page.obj('ImgNew', 'surface_old', '', PR_LEFT=180, PR_TOP=330, PR_SOURCE=q('z-green.gal'), PR_PRIORITY=200)
    page.obj('Caption', 'surface_label', '', PR_LEFT=8, PR_TOP=290, PR_FONTHEIGHT=18, PR_FONTCOLOR=0xffffff,
             PR_TEXT=q('BACKSURFACE: GREEN -> RED after Flip'), PR_PRIORITY=10000)
    page.wait(2500)
    page.add('ObjDel', Name=q('d0_a'))
    page.color('ImgNew', 'd0_a', 'cell_00', False)
    page.add('SetProp', ObjName=q('d1_a'), ObjProp='PR_PRIORITY', Value=10)
    page.add('SetProp', ObjName=q('heading'), ObjProp='PR_TEXT', Value=q('Z3 PHASE B: GREEN / RED / GREEN; surface RED'))
    page.add('ImgNew', PR_NAME=q('surface_new'), PR_PARENT='BACKSURFACE', PR_LEFT=180, PR_TOP=330, PR_SOURCE=q('z-red.gal'), PR_PRIORITY=201)
    page.add('Flip', Wipe=0, Time=0, Act='FL_OUT', Targets=q('surface_old'), Delete='TRUE', Source=q(''), StopEvent='FALSE')
    page.wait(2500)
    page.add('SetProp', ObjName=q('d1_a'), ObjProp='PR_PRIORITY', Value=0)
    page.add('SetProp', ObjName=q('heading'), ObjProp='PR_TEXT', Value=q('Z3 PHASE C: GREEN / GREEN / GREEN; surface stays RED'))
    page.wait(2500)
    page.write(output, 'z-order-dynamic')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path)
    generate(parser.parse_args().output)
