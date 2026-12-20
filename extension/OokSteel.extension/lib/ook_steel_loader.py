# -*- coding: utf-8 -*-
"""Loads the Ook Steel DLLs for the running Revit version (from bytes, files are not locked)
and runs a command. A new build in bin/<version> is picked up on the next click."""
import os
import System
from System import Array, Object, AppDomain
from System.IO import File, Directory
from System.Reflection import Assembly

EXT_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def run(uiapp, command):
    ver = uiapp.Application.VersionNumber
    folder = os.path.join(EXT_DIR, 'dlls', ver)
    core_path = os.path.join(folder, 'Ook.Steel.Core.dll')
    if not os.path.exists(core_path):
        from Autodesk.Revit.UI import TaskDialog
        TaskDialog.Show('Ook', 'Ook Steel Connections does not support Revit {} (no files in {}).'.format(ver, folder))
        return
    stamp = folder + '|' + '|'.join(str(File.GetLastWriteTimeUtc(f).Ticks) for f in sorted(Directory.GetFiles(folder, 'Ook.Steel.*.dll')))
    dom = AppDomain.CurrentDomain
    core = dom.GetData('OokSteel.Core')
    if core is None or dom.GetData('OokSteel.Stamp') != stamp:
        core = Assembly.Load(File.ReadAllBytes(core_path))
        dom.SetData('OokSteel.Core', core)
        dom.SetData('OokSteel.Stamp', stamp)
    loader = core.GetType('Ook.Steel.Core.Loader')
    loader.GetMethod('Run').Invoke(None, Array[Object]([uiapp, folder, command]))
