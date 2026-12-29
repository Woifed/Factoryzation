//! Диагностика: CPU-профайлер и GPU-таймстемпы.

pub mod gpu_profiler;
pub mod profiler;

pub use gpu_profiler::GpuProfiler;
pub use profiler::Profiler;
