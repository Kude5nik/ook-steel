# -*- coding: utf-8 -*-
"""pyRevit runs this when it loads the extension (Revit start, pyRevit Reload). The plugin starts watching for changes that the user
makes by hand on the parts of a connection, so that the panel comes also when no Ook button was pressed yet."""
import os
import sys

try:
    _dir = os.path.dirname(os.path.abspath(__file__))
    _lib = os.path.join(_dir, 'lib')
    if _lib not in sys.path:
        sys.path.append(_lib)
    try:
        uiapp = __revit__
    except NameError:
        from pyrevit import HOST_APP
        uiapp = HOST_APP.uiapp
    # a Revit version without plugin files: no message at every start
    if os.path.exists(os.path.join(_dir, 'dlls', uiapp.Application.VersionNumber, 'Ook.Steel.dll')):
        import ook_steel_loader
        ook_steel_loader.run(uiapp, 'Watch')
except Exception:
    pass
