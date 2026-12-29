#pragma once
#include <cstdint>

// Only used after the player selects Spaced. The marker is a game
// frame number, not an ID for each individual picture in a 2x pair.
namespace spaced_2x
{
constexpr int unknown = -2;
struct Picture
{
	bool active = false;
	uint32_t marker = 0;
	// Relative to marker: -1 previous real, 0 midpoint, 1 real, 2 next midpoint.
	int step = unknown, fallback = unknown;
};

struct Phase
{
	int step = unknown;
	unsigned pairs = 0;

	void advance(bool new_frame, unsigned previous_count, unsigned confirm)
	{
		if (step != unknown)
		{
			step += new_frame ? -1 : 1;
			if (step < -1 || step > 2) step = unknown;
		}
		if (!new_frame) return;
		pairs = previous_count == 2 ? (pairs < 6 ? pairs + 1 : 6) : 0;
		if (pairs >= 2 && (step == unknown || pairs >= confirm)) step = 0;
	}
};

struct Tracker
{
	Phase short_run, continuous;
	uint64_t last_us = 0, gap = 0;
	uint32_t marker = 0;
	unsigned seen = 0;
	uint64_t frame_gap = 0;

	Picture observe(uint32_t index, uint64_t us)
	{
		const uint32_t advance = index - marker;
		const uint64_t dt = us - last_us;
		// Batched 2x delivery alternates a short intra-marker gap and a
		// long marker-boundary gap. Compare each with its own history.
		const uint64_t expected = advance ? frame_gap : gap;
		// A 1.4 ms repeat can take 3.5 ms without losing a picture. Treat
		// it as the same burst when both samples are short relative to
		// the group boundary. Uniform delivery still checks both gaps.
		const bool burst = !advance && frame_gap >= 12000 &&
			expected <= frame_gap / 4 && dt <= frame_gap / 4;
		const bool timing_break = !burst && expected && (dt < expected * 2 / 3 || dt > expected * 3 / 2);
		if (!seen || us <= last_us || dt > 60000 || advance > 1 || timing_break)
		{
			*this = {};
			seen = 1;
			marker = index;
			last_us = us;
			return {true, index};
		}

		// A 1,2,2,3 marker sequence still represents four pairs. While
		// delivery follows either cadence, keep stepping until six full
		// pairs disagree. An unobservable drop has the same marker sequence;
		// fallback reacquires after two pairs, continuity after six.
		short_run.advance(advance != 0, seen, 2);
		continuous.advance(advance != 0, seen, 6);
		if (continuous.step == unknown) continuous = short_run;

		seen = advance ? 1 : (seen < 4 ? seen + 1 : 4);
		uint64_t &cadence = advance ? frame_gap : gap;
		cadence = cadence ? (cadence * 7 + dt) / 8 : dt;
		marker = index;
		last_us = us;
		return {true, index, continuous.step, short_run.step};
	}
};
}
