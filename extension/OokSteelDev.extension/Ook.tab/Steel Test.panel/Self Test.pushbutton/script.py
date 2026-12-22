# -*- coding: utf-8 -*-
import os
import sys

# the loader lives in the shipped extension next to this one
# (<extensions>/OokSteelDev.extension/Ook.tab/Steel Test.panel/Self Test.pushbutton/script.py)
_dir = os.path.abspath(__file__)
for _ in range(5):
    _dir = os.path.dirname(_dir)
_lib = os.path.join(_dir, 'OokSteel.extension', 'lib')
if _lib not in sys.path:
    sys.path.append(_lib)

from ook_steel_loader import run
run(__revit__, "SelfTest")
