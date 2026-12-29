/*************************************************************************
  \file       WorkerPool.cpp
  \brief
    See WorkerPool.h.
*************************************************************************/
#include "Threading/WorkerPool.h"

#include <algorithm>
#include <charconv>
#include <chrono>
#include <cstdlib>
#include <string>

#if defined(_M_X64) || defined(_M_IX86) || defined(__x86_64__) || defined(__i386__)
    #include <immintrin.h>
    #define CRUCIBLE_SPIN_PAUSE() _mm_pause()
#else
    #define CRUCIBLE_SPIN_PAUSE() std::this_thread::yield()
#endif

namespace Crucible {

    namespace {
        // True while this thread is running a loop's item (so a nested ParallelFor runs inline).
        thread_local bool t_inLoop = false;

        // How long a worker keeps checking for the next loop before it goes to sleep.
        constexpr auto kSpinTime = std::chrono::microseconds(50);
    }

    uint32_t WorkerPool::DefaultWorkerCount() {

        const unsigned hardware = std::thread::hardware_concurrency();
        if (hardware <= 1) { return 0; }
        return std::min<uint32_t>(hardware - 1, kMaxDefaultWorkers);

    }   // WorkerPool::DefaultWorkerCount()

    uint32_t WorkerPool::StartupWorkerCount() {

        std::string text;
#ifdef _WIN32
        // _dupenv_s: MSVC warns about getenv (as Profiler.cpp does).
        char*  value = nullptr;
        size_t size  = 0;
        if (_dupenv_s(&value, &size, "CRU_WORKERS") == 0 && value != nullptr) {
            text = value;
            std::free(value);
        }
#else
        if (const char* value = std::getenv("CRU_WORKERS")) { text = value; }
#endif
        uint32_t count = 0;
        const char* const end = text.data() + text.size();
        const auto [stop, error] = std::from_chars(text.data(), end, count);
        if (error != std::errc{} || stop != end) { return DefaultWorkerCount(); }   // unset, or not a whole number
        return std::min(count, kMaxWorkers);

    }   // WorkerPool::StartupWorkerCount()

    WorkerPool::WorkerPool(uint32_t workerCount) {

        m_threads.reserve(workerCount);
        for (uint32_t i = 0; i < workerCount; ++i) { m_threads.emplace_back([this] { WorkerMain(); }); }

    }   // WorkerPool::WorkerPool()

    WorkerPool::~WorkerPool() {

        {
            std::lock_guard<std::mutex> lock(m_mutex);
            m_stop = true;
            m_generation.fetch_add(1, std::memory_order_release);
        }
        m_wake.notify_all();
        for (std::thread& t : m_threads) { t.join(); }

    }   // WorkerPool::~WorkerPool()

    void WorkerPool::Run(uint32_t count, Invoke invoke, void* context) {

        // Nested, or another thread's loop is running: just do it here.
        if (t_inLoop || !m_dispatch.try_lock()) {
            SerialFor(count, [&](uint32_t i) { invoke(context, i); });
            return;
        }
        std::lock_guard<std::mutex> dispatch(m_dispatch, std::adopt_lock);

        {
            std::lock_guard<std::mutex> lock(m_mutex);
            m_invoke  = invoke;
            m_context = context;
            m_count   = count;
            m_next.store(0, std::memory_order_relaxed);
            m_error   = nullptr;
            m_open    = true;
            m_generation.fetch_add(1, std::memory_order_release);
        }
        m_wake.notify_all();

        t_inLoop = true;
        Work();
        t_inLoop = false;

        // Every item has been taken: close the loop, so a worker that wakes now stays out, and
        // wait for those inside. Only then may its function and context go away.
        std::exception_ptr error;
        {
            std::unique_lock<std::mutex> lock(m_mutex);
            m_open = false;
            m_done.wait(lock, [this] { return m_joined == 0; });
            error = m_error;
            m_error = nullptr;
        }
        if (error) { std::rethrow_exception(error); }

    }   // WorkerPool::Run()

    void WorkerPool::Work() {

        for (uint32_t i = m_next.fetch_add(1, std::memory_order_relaxed); i < m_count; i = m_next.fetch_add(1, std::memory_order_relaxed)) {
            try {
                m_invoke(m_context, i);
            } catch (...) {
                std::lock_guard<std::mutex> lock(m_errorMutex);
                if (!m_error || i < m_errorItem) { m_error = std::current_exception(); m_errorItem = i; }
            }
        }

    }   // WorkerPool::Work()

    void WorkerPool::WorkerMain() {

        uint64_t seen = 0;
        for (;;) {
            // A loop often follows the last one within microseconds: check for a while before
            // paying for a sleep and a wake-up.
            bool ready = false;
            const auto spinUntil = std::chrono::steady_clock::now() + kSpinTime;
            for (uint32_t spin = 0; !ready; ++spin) {
                ready = m_generation.load(std::memory_order_acquire) != seen;
                if (!ready && (spin & 63) == 63 && std::chrono::steady_clock::now() >= spinUntil) { break; }
                if (!ready) { CRUCIBLE_SPIN_PAUSE(); }
            }
            if (!ready) {
                std::unique_lock<std::mutex> lock(m_mutex);
                m_wake.wait(lock, [&] { return m_generation.load(std::memory_order_relaxed) != seen; });
            }

            // Join under the lock, or stay out if the loop has already closed. Stop is checked under
            // the same lock: checked earlier, a stop in between would pass for a closed loop.
            {
                std::lock_guard<std::mutex> lock(m_mutex);
                if (m_stop) { return; }
                seen = m_generation.load(std::memory_order_relaxed);
                if (!m_open) { continue; }
                ++m_joined;
            }

            t_inLoop = true;
            Work();
            t_inLoop = false;

            std::lock_guard<std::mutex> lock(m_mutex);
            if (--m_joined == 0) { m_done.notify_one(); }
        }

    }   // WorkerPool::WorkerMain()

}   // NAMESPACE CRUCIBLE
