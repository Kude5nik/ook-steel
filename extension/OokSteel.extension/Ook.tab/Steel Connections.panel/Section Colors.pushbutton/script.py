# -*- coding: utf-8 -*-
# Shift+click runs the developer test (model is not changed).
from ook_steel_loader import run
run(__revit__, "ColorsTest" if __shiftclick__ else "SectionColors")
