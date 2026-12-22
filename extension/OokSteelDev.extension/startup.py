# -*- coding: utf-8 -*-
"""Developer extension, not shipped: Self Test button and the command file watcher.
pyRevit runs this when it loads the extension (Revit start, pyRevit Reload): starts the watcher
(OokSteel.extension/dlls/<version>/ook-command.txt), so tests can run without clicking an Ook button first."""
import os
import sys
import datetime

EXT_DIR = os.path.dirname(os.path.abspath(__file__))
_note = os.path.join(EXT_DIR, 'startup.log')


def _w(text):
    try:
        with open(_note, 'a') as f:
            f.write('{} {}\n'.format(datetime.datetime.now().strftime('%Y-%m-%d %H:%M:%S'), text))
    except Exception:
        pass


try:
    _w('startup.py running')
    lib = os.path.join(os.path.dirname(EXT_DIR), 'OokSteel.extension', 'lib')
    if lib not in sys.path:
        sys.path.append(lib)
    try:
        uiapp = __revit__
    except NameError:
        from pyrevit import HOST_APP
        uiapp = HOST_APP.uiapp
    import ook_steel_loader
    ook_steel_loader.run(uiapp, 'Watch')
    _w('watcher requested')
except Exception:
    import traceback
    _w(traceback.format_exc())
