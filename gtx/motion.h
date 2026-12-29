#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>

// Visual correction for an interpolated first-person picture. No input queries,
// scheduling, extrapolation or per-picture allocation. Each timeline (submission
// and late aim) owns one real endpoint. Generated pictures never replace it.
namespace gtx_motion
{
struct Picture
{
	uint64_t present = 0, period_us = 0, epoch = 0;
	uint32_t marker = 0, generation = 0, part = 0, size = 0;
	int delay_ms = 0;
	bool enabled = false;
	bool real() const { return size && part == size; }
	bool valid() const { return (size == 2 || size == 3) && part && part <= size && period_us >= 4000 && period_us <= 90000; }
};

struct Aim
{
	Picture picture;
	uint64_t us = 0;
	int64_t sum[2] = {};
	double gain[2] = {}, turn[2] = {};
	// Minimum contribution of this endpoint needed to stay at or past
	// the generated picture's own sampled mouse position.
	double min_share = 0;
};

struct Correction
{
	double turn[2] = {};
	double share = 0;
};

struct Track
{
	Aim real;
	uint64_t previous_present = 0;

	// Commit only after a successful submission or late rewrite. A gap in
	// presents, even in the middle of a triple, discards the old endpoint.
	void commit(const Aim &a)
	{
		if (!a.picture.valid() || !a.picture.enabled || (!a.picture.real() && a.picture.present != previous_present + 1))
			real = {};
		else if (a.picture.real())
			real = a;
		previous_present = a.picture.present;
	}

	bool resolve(const Aim &a, Correction &out) const
	{
		const Picture &p = a.picture, &b = real.picture;
		if (!p.valid() || !p.enabled || p.real() || !b.real() || b.size != p.size ||
			p.present != previous_present + 1 || p.present != b.present + p.part ||
			p.marker != b.marker + 1 || p.generation != b.generation || p.epoch != b.epoch ||
			p.delay_ms != b.delay_ms || a.us <= real.us)
			return false;

		// Between pictured cameras the scene, including recoil and roll, is
		// already at its own phase. Interpolate only the two *corrections*.
		// For a burst the first and last corrections have virtually the same
		// sample time. For separate arrivals give back the part of the mouse
		// travel already accounted for by the elapsed time. At an even cadence
		// this retains the newest permitted input in full.
		const double part = double(p.part) / p.size;
		const double elapsed = double(a.us - real.us);
		const double interval = part * p.period_us;
		if (elapsed < interval * 0.4 || elapsed > p.period_us * 1.55)
			return false;
		out.share = std::clamp(std::max(interval / elapsed, a.min_share), part, 1.0);
		for (int i = 0; i != 2; ++i)
		{
			// Never revive a previously trusted axis or mix calibration epochs.
			if (!std::isfinite(a.gain[i]) || std::abs(a.gain[i] - real.gain[i]) > std::abs(a.gain[i]) * 0.025)
				return false;
			const double travel = (double(a.sum[i]) - double(real.sum[i])) * a.gain[i];
			out.turn[i] = real.turn[i] + part * (a.turn[i] - real.turn[i]) + (out.share - part) * travel;
			if (!std::isfinite(out.turn[i]) || std::abs(out.turn[i]) >= 0.6 || std::abs(travel) >= 0.6)
				return false;
		}
		return true;
	}
};

// Gate wake times do not measure scanout. Keep the two directions separate
// so long + short intervals cannot average into a deceptively even cadence.
struct Stats
{
	uint64_t entered = 0, adjusted = 0, fallback = 0, within = 0, within_us = 0, short_gaps = 0;
	uint64_t between = 0, between_us = 0, max_gap_us = 0, max_lock_us = 0, max_rewrite_us = 0;
};

struct Monitor
{
	Picture last;
	uint64_t at = 0;
	Stats stats;

	void record(const Picture &p, uint64_t now, bool adjusted)
	{
		if (p.valid())
		{
			++stats.entered;
			if (adjusted) ++stats.adjusted;
			else if (p.enabled && !p.real()) ++stats.fallback;
			if (at && now > at && p.present == last.present + 1 && last.size == p.size &&
				last.epoch == p.epoch && last.generation == p.generation)
			{
				const uint64_t gap = now - at;
				stats.max_gap_us = std::max(stats.max_gap_us, gap);
				if (last.marker == p.marker && last.part + 1 == p.part)
				{
					++stats.within;
					stats.within_us += gap;
					if (gap < p.period_us / (2 * p.size)) ++stats.short_gaps;
				}
				else if (last.real() && last.marker + 1 == p.marker && p.part == 1)
				{
					++stats.between;
					stats.between_us += gap;
				}
			}
		}
		last = p;
		at = now;
	}
};
}
