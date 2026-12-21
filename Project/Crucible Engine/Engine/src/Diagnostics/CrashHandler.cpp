/*************************************************************************
* \file:         CrashHandler.cpp
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          12 December 2026
* \version       1.0
* \brief         See CrashHandler.h.
*
* \details
*                What happens on a crash, in this order, and why:
*                1. The crashed thread starts a report thread and waits for
*                   it. The crashed thread does as little as it can: it may
*                   have no stack left (a stack overflow), or have stopped
*                   halfway through something.
*                2. The report thread writes the minidump first. It needs
*                   nothing from the engine, so it works even when the crash
*                   broke the heap or the logger.
*                3. Then the log: one FATAL line, which flushes everything
*                   still buffered, and a copy beside the dump (the next run
*                   starts a fresh crucible.log over the old one).
*                4. Then the message box. The crashed thread waits at most
*                   10 s for steps 2 and 3: if the crash left the heap
*                   locked they could hang, and a game that hangs is worse
*                   than one that closes. Once they are done it waits for
*                   the box to be closed.
*                5. The process ends on the spot (TerminateProcess), without
*                   destructors: running them in a broken program could
*                   crash again halfway through.
*
* \history
*    -v1.0       first version
*
**************************************************************************/
#include "Diagnostics/CrashHandler.h"

#ifdef _WIN32

// STL
#include <atomic>
#include <csignal>      // std::signal, SIGABRT
#include <cstdint>      // std::uintptr_t
#include <cstdio>       // swprintf_s
#include <cwchar>       // wcsncpy_s
#include <filesystem>
#include <format>
#include <iterator>     // std::size
#include <string>

// Crucible engine
#include "AssetPipe/AssetPaths.h"       // PathToUtf8
#include "Diagnostics/Logger.h"
#include "Systems/UserDataPath.h"

// Windows last, so its macros (ERROR, ...) can't clash with engine names.
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <dbghelp.h>    // MiniDumpWriteDump

// Here rather than in CMake: this is the only file that needs it, and
// dbghelp.dll ships with every Windows, so players need nothing extra.
#pragma comment(lib, "dbghelp.lib")

namespace Crucible::Debug {

    namespace {

        // Everything the report needs, worked out at install time while the
        // program is healthy. Plain arrays, not std::wstring: at crash time
        // the heap may be what broke. Never freed, so the Debug build's leak
        // report can't list them either.
        wchar_t s_folder[MAX_PATH]  = {};   // <data folder>\Crashes
        wchar_t s_logFile[MAX_PATH] = {};   // the log being written; empty if there is none
        wchar_t s_title[128]        = {};   // the message box's title

        // Made at install time too: making one can fail in a broken process.
        HANDLE s_reportWritten = nullptr;   // set once the dump and the log are written

        // What crashed, for the report thread. Globals, not a struct on the
        // crashed thread's stack: that stack may be what ran out.
        EXCEPTION_POINTERS* s_exception = nullptr;   // nullptr for abort()
        DWORD               s_threadId  = 0;

        // Only the first crash is reported. See HandleCrash.
        std::atomic<bool>  s_crashing{ false };
        std::atomic<DWORD> s_reportThreadId{ 0 };

        // A name for the common crash codes; the number is logged as well.
        const char* CodeName(DWORD code) {

            switch (code) {
            case EXCEPTION_ACCESS_VIOLATION:      return "access violation";
            case EXCEPTION_STACK_OVERFLOW:        return "stack overflow";
            case EXCEPTION_INT_DIVIDE_BY_ZERO:    return "integer divide by zero";
            case EXCEPTION_ILLEGAL_INSTRUCTION:   return "illegal instruction";
            case EXCEPTION_ARRAY_BOUNDS_EXCEEDED: return "array bounds exceeded";
            case EXCEPTION_IN_PAGE_ERROR:         return "in-page error";
            case 0xE06D7363:                      return "uncaught C++ exception";   // the code MSVC throws C++ exceptions with
            default:                              return "unhandled exception";
            }

        }   // CodeName()

        // "Engine.dll+0x1a2b3c": the module the address is in, and how far
        // into it. With that build's .pdb, Visual Studio turns it into a
        // line of code even without the dump.
        std::string WhereIs(const void* address) {

            HMODULE module = nullptr;
            if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                                    static_cast<LPCWSTR>(address), &module)) {
                return std::format("{} (in no module)", address);
            }
            wchar_t path[MAX_PATH] = {};
            GetModuleFileNameW(module, path, MAX_PATH);
            const std::uintptr_t offset = reinterpret_cast<std::uintptr_t>(address) - reinterpret_cast<std::uintptr_t>(module);
            return std::format("{}+0x{:x}", PathToUtf8(std::filesystem::path(path).filename()), offset);

        }   // WhereIs()

        // One line on what happened, for the log.
        std::string Describe() {

            if (s_exception == nullptr) {
                return std::format("abort() was called (thread {})", s_threadId);
            }
            const EXCEPTION_RECORD& record = *s_exception->ExceptionRecord;
            std::string text = std::format("{} (0x{:08X}) at {}", CodeName(record.ExceptionCode),
                                           record.ExceptionCode, WhereIs(record.ExceptionAddress));

            // An access violation also says what it tried to do, and where:
            // "reading address 0x0" is the classic null pointer.
            if (record.ExceptionCode == EXCEPTION_ACCESS_VIOLATION && record.NumberParameters >= 2) {
                const ULONG_PTR action = record.ExceptionInformation[0];
                text += std::format(", {} address 0x{:x}", action == 1 ? "writing" : action == 8 ? "executing" : "reading",
                                    record.ExceptionInformation[1]);
            }
            return text + std::format(" (thread {})", s_threadId);

        }   // Describe()

        // The report thread: steps 2 to 4 in the file's details.
        DWORD WINAPI WriteReport(void*) {

            s_reportThreadId = GetCurrentThreadId();

            // Crash_2026-12-12_19-03-55: sorts by time, and one crash's .dmp
            // and .log sit together.
            SYSTEMTIME now{};
            GetLocalTime(&now);
            wchar_t base[MAX_PATH] = {};
            swprintf_s(base, L"%ls\\Crash_%04u-%02u-%02u_%02u-%02u-%02u", s_folder,
                       now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond);
            CreateDirectoryW(s_folder, nullptr);   // fails harmlessly when it is already there

            // The minidump, first: it needs nothing from the engine.
            wchar_t dumpPath[MAX_PATH] = {};
            swprintf_s(dumpPath, L"%ls.dmp", base);
            bool dumped = false;
            const HANDLE file = CreateFileW(dumpPath, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
            if (file != INVALID_HANDLE_VALUE) {
                MINIDUMP_EXCEPTION_INFORMATION info{ s_threadId, s_exception, FALSE };
                // Every thread's call stack, plus the memory their locals point
                // at (to see the object a crash was using). Not the whole heap:
                // that would be hundreds of MB.
                const auto type = static_cast<MINIDUMP_TYPE>(MiniDumpWithIndirectlyReferencedMemory | MiniDumpWithThreadInfo);
                dumped = MiniDumpWriteDump(GetCurrentProcess(), GetCurrentProcessId(), file, type,
                                           s_exception != nullptr ? &info : nullptr, nullptr, nullptr) != FALSE;
                CloseHandle(file);
            }

            // The log: the FATAL line flushes every line buffered before it,
            // then the copy keeps it safe from the next run.
            LogCrash(std::format("CRASH: {}. Crash report: {}", Describe(), PathToUtf8(std::filesystem::path(dumped ? dumpPath : s_folder))));
            if (s_logFile[0] != L'\0') {
                wchar_t logCopy[MAX_PATH] = {};
                swprintf_s(logCopy, L"%ls.log", base);
                CopyFileW(s_logFile, logCopy, FALSE);
            }
            SetEvent(s_reportWritten);

            // Tell the person what happened and where the report is. Release
            // builds have no console, so without this the window just vanishes.
            wchar_t text[1024] = {};
            if (dumped) {
                swprintf_s(text, L"%ls has crashed.\n\nA crash report was saved in:\n%ls\n\n"
                                 L"Please send the newest .dmp and .log files from there to the team.", s_title, s_folder);
            }
            else {
                swprintf_s(text, L"%ls has crashed.\n\nThe crash report could not be written to:\n%ls", s_title, s_folder);
            }
            MessageBoxW(nullptr, text, s_title, MB_OK | MB_ICONERROR | MB_SETFOREGROUND | MB_TOPMOST);
            return 0;

        }   // WriteReport()

        // Both ways in end up here: step 1 and step 5 in the file's details.
        void HandleCrash(EXCEPTION_POINTERS* exception, UINT exitCode) {

            // Only the first crash reports. The report thread crashing too
            // ends the process at once (nothing left to wait for); another
            // thread crashing meanwhile waits for the first report to end it.
            if (s_crashing.exchange(true)) {
                if (GetCurrentThreadId() == s_reportThreadId) TerminateProcess(GetCurrentProcess(), exitCode);
                Sleep(INFINITE);
            }
            s_exception = exception;
            s_threadId  = GetCurrentThreadId();

            // A fresh thread with a fresh stack writes the report.
            const HANDLE thread = CreateThread(nullptr, 0, &WriteReport, nullptr, 0, nullptr);
            if (thread != nullptr && WaitForSingleObject(s_reportWritten, 10'000) == WAIT_OBJECT_0) {
                WaitForSingleObject(thread, INFINITE);   // the message box
            }

            // Now, with no destructors or atexit functions.
            TerminateProcess(GetCurrentProcess(), exitCode);

        }   // HandleCrash()

        // Windows calls this for an exception nothing else handled: an access
        // violation, a stack overflow, a divide by zero... Not while a
        // debugger is attached: the debugger gets the crash instead.
        LONG WINAPI OnUnhandledException(EXCEPTION_POINTERS* exception) {

            HandleCrash(exception, exception->ExceptionRecord->ExceptionCode);
            return EXCEPTION_EXECUTE_HANDLER;   // not reached: HandleCrash ends the process

        }   // OnUnhandledException()

        // abort() isn't an exception, so it needs its own way in. It is how
        // CRU_FATAL ends, and how a C++ exception nothing caught on another
        // thread (std::terminate) or a pure virtual call ends.
        void OnAbort(int) {

            // With a debugger attached, carry on into abort(), which stops
            // in the debugger.
            if (IsDebuggerPresent()) return;
            HandleCrash(nullptr, 3);   // 3: the exit code abort() itself uses

        }   // OnAbort()

    }   // ANONYMOUS NAMESPACE

    void InstallCrashHandler(const std::string_view& appTitle) {

        // Every path and name now, while it is still safe to allocate.
        const std::filesystem::path folder = UserDataDirectory() / "Crashes";
        wcsncpy_s(s_folder, folder.c_str(), _TRUNCATE);
        wcsncpy_s(s_logFile, LogFilePath().c_str(), _TRUNCATE);
        const int length = MultiByteToWideChar(CP_UTF8, 0, appTitle.data(), static_cast<int>(appTitle.size()),
                                               s_title, static_cast<int>(std::size(s_title)) - 1);
        s_title[length > 0 ? length : 0] = L'\0';
        s_reportWritten = CreateEventW(nullptr, TRUE, FALSE, nullptr);   // manual reset: stays set once set

        // After a stack overflow, Windows leaves the handlers only the stack
        // that is left, which is not enough to get to ours: the process died
        // with no report. This keeps 64 KB of this thread's 1 MB stack back
        // for them. Only for this (the main) thread, where runaway recursion
        // in game code would happen.
        ULONG stackForHandlers = 64 * 1024;
        SetThreadStackGuarantee(&stackForHandlers);

        SetUnhandledExceptionFilter(&OnUnhandledException);
        std::signal(SIGABRT, &OnAbort);

        CRU_INFO("Crash handler installed: a crash leaves a report in '{}'", PathToUtf8(folder));

    }   // InstallCrashHandler()

}   // NAMESPACE CRUCIBLE::DEBUG

#else

namespace Crucible::Debug {

    // Windows only for now: elsewhere a crash ends the program as it always did.
    void InstallCrashHandler(const std::string_view&) {}

}   // NAMESPACE CRUCIBLE::DEBUG

#endif
