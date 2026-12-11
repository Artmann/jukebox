CREATE TABLE `skip_segments` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`movie_id` integer,
	`episode_id` integer,
	`source_key` text NOT NULL,
	`segments` text NOT NULL,
	`fetched_at` integer NOT NULL,
	FOREIGN KEY (`movie_id`) REFERENCES `movies`(`id`) ON UPDATE no action ON DELETE cascade,
	FOREIGN KEY (`episode_id`) REFERENCES `episodes`(`id`) ON UPDATE no action ON DELETE cascade
);
--> statement-breakpoint
CREATE UNIQUE INDEX `skip_segments_movie_idx` ON `skip_segments` (`movie_id`);--> statement-breakpoint
CREATE UNIQUE INDEX `skip_segments_episode_idx` ON `skip_segments` (`episode_id`);