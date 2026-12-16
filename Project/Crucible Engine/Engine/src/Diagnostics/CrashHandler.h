/*************************************************************************
* \file:         CrashHandler.h
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          12 December 2026
* \version       1.0
* \brief
*                Catches the crashes C++ can't (an access violation, a stack
*                overflow, abort()) and leaves a crash report behind: a
*                minidump and a copy of the log.
*
* \details
*                Without it, a crash in the Release game just closes the
*                window, and the last Info lines are lost: the log only
*                flushes at once for Error and above. Unity does the same
*                thing (crash.dmp and the Player.log, in a Crashes folder).
*
*                On a crash it writes, into <data folder>\Crashes\:
*                  Crash_<date>_<time>.dmp   the call stacks of every thread.
*                                            Open it in Visual Studio with
*                                            the build's .pdb files beside
*                                            the .exe to see function names.
*                  Crash_<date>_<time>.log   the log up to the crash, with a
*                                            last FATAL line saying what
*                                            happened and in which module.
*                then shows a message box with the folder, and ends the
*                process. <data folder> is %LOCALAPPDATA%\<game name> for
*                the game, and beside the .exe for the editor
*                (Systems/UserDataPath.h).
*
*                Does nothing while a debugger is attached: Visual Studio
*                stops on the crash instead, as before.
*
*                Known gap: a stack overflow on the main thread is caught by
*                Mono's own handler first, which ends the game with exit
*                code 1 and no report (the log is still written up to the
*                crash). Tested on 13 December 2026: an access violation on
*                the main thread or on a worker thread, and abort(), all
*                leave a report.
*
* \history
*    -v1.0       first version
*
**************************************************************************/
#pragma once

// STL
#include <string_view>

// Crucible engine
#include "EngineExport.h"

namespace Crucible::Debug {

    /*!
        \brief
        Installs the crash handler for the whole process. Call it once in
        main(), right after the LogSession: the report goes beside the log,
        and a crash before this line gets no report.

        \param appTitle
        The message box's title, such as the game's name. UTF-8.
    */
    ENGINE_API void InstallCrashHandler(const std::string_view& appTitle);

}   // NAMESPACE CRUCIBLE::DEBUG
