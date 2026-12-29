/*************************************************************************
  \file       WorkerPool.h
  \brief
    A small pool of worker threads that splits one loop across them:
    ParallelFor(count, fn) runs fn(0) .. fn(count - 1), spread over the
    workers and the calling thread, and returns when every call is done.
  \details
    Core owns one pool for the whole engine. The renderer uses it for its
    per-view culling and batching (RenderScene), and ECS systems use it
    through SystemContext::ParallelFor (ECS/Systems/SystemContext.h).

    - The calling thread works too, so a pool of N workers runs a loop on
      N + 1 threads. Items are handed out one at a time from a shared
      counter, so uneven items balance themselves.
    - Between loops the workers wait on a condition variable. Right after a
      loop they spin for a short while first, because loops often come back
      to back within a frame and waking a sleeping thread takes time.
    - A worker joins a loop before it takes any item. Once the items have
      run out the loop is closed, and the caller waits only for the workers
      that joined: one that wakes too late finds it closed and never touches it.
    - An exception thrown by fn is caught, the other items still run, and it is
      rethrown from ParallelFor once the loop has finished (the one from the
      lowest i, if several). The same with any number of workers, 0 included.
    - ParallelFor called from inside a loop, or while another thread's loop
      is running, simply runs on the calling thread.
    - fn(i) calls run at the same time on different threads: each must only
      write what belongs to its own i.
*************************************************************************/
#pragma once

#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <exception>
#include <mutex>
#include <thread>
#include <type_traits>
#include <vector>

namespace Crucible {

    class WorkerPool {
    public:
        /// At most this many workers are started by default (the caller makes one more thread).
        static constexpr uint32_t kMaxDefaultWorkers = 7;

        /// Hardware threads minus one (the caller), at most kMaxDefaultWorkers; 0 on a single core.
        static uint32_t DefaultWorkerCount();

        /// The most workers CRU_WORKERS can ask for.
        static constexpr uint32_t kMaxWorkers = 64;

        /*********************************************************************
         \brief  How many workers the engine starts: the CRU_WORKERS environment
                 variable (0 = everything runs on the calling thread, at most
                 kMaxWorkers), or DefaultWorkerCount() when it is unset or not a
                 whole number.
         *********************************************************************/
        static uint32_t StartupWorkerCount();

        /*********************************************************************
         \brief  Starts the workers.
         \param[in] workerCount  Threads to start besides the caller's; 0 =
                                 none (every loop runs on the caller).
         *********************************************************************/
        explicit WorkerPool(uint32_t workerCount = DefaultWorkerCount());
        ~WorkerPool();

        WorkerPool(const WorkerPool&) = delete;
        WorkerPool& operator=(const WorkerPool&) = delete;

        /// Threads a loop runs on: the workers plus the calling thread.
        uint32_t ThreadCount() const { return static_cast<uint32_t>(m_threads.size()) + 1; }

        /*********************************************************************
         \brief  Runs fn(i) for every i in [0, count), spread over the workers
                 and the calling thread, and returns when all have finished.
         \param[in] count  Number of calls.
         \param[in] fn     Callable as fn(uint32_t). Must be safe to call
                           concurrently for different i.
         *********************************************************************/
        template <typename Fn>
        void ParallelFor(uint32_t count, Fn&& fn) {
            if (count == 0) { return; }
            if (m_threads.empty() || count == 1) { SerialFor(count, fn); return; }
            using F = std::remove_reference_t<Fn>;
            Run(count, [](void* context, uint32_t i) { (*static_cast<F*>(context))(i); },
                const_cast<void*>(static_cast<const void*>(&fn)));
        }

        /*********************************************************************
         \brief  ParallelFor on the calling thread only, with the same rules for
                 exceptions: every i runs, then the first exception is rethrown.
         *********************************************************************/
        template <typename Fn>
        static void SerialFor(uint32_t count, Fn&& fn) {
            std::exception_ptr error;
            for (uint32_t i = 0; i < count; ++i) {
                try { fn(i); }
                catch (...) { if (!error) { error = std::current_exception(); } }
            }
            if (error) { std::rethrow_exception(error); }
        }

    private:
        using Invoke = void (*)(void*, uint32_t);

        void Run(uint32_t count, Invoke invoke, void* context);
        void WorkerMain();
        void Work();   // takes items of the current loop until none are left

        std::vector<std::thread>  m_threads;

        std::mutex                m_dispatch;          // held by the thread whose loop is running
        std::mutex                m_mutex;             // guards the fields below that are not atomic
        std::condition_variable   m_wake;              // workers: a new loop, or stop
        std::condition_variable   m_done;              // caller: every worker that joined has finished
        std::atomic<uint64_t>     m_generation{ 0 };   // +1 per loop (and on stop)
        bool                      m_stop = false;      // the pool is being destroyed
        bool                      m_open = false;      // workers may still join the current loop
        uint32_t                  m_joined = 0;        // workers inside the current loop

        // The current loop. Written under m_mutex before it opens; a worker reads it only after
        // joining (under m_mutex), and the caller does not return while any worker is inside.
        Invoke                    m_invoke = nullptr;
        void*                     m_context = nullptr;
        uint32_t                  m_count = 0;
        std::atomic<uint32_t>     m_next{ 0 };
        std::mutex                m_errorMutex;
        std::exception_ptr        m_error;             // the exception from the lowest item so far
        uint32_t                  m_errorItem = 0;     // the item it came from
    };

}   // NAMESPACE CRUCIBLE
