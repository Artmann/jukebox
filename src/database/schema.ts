import {
  sqliteTable,
  text,
  integer,
  real,
  uniqueIndex
} from 'drizzle-orm/sqlite-core'

export const profiles = sqliteTable('profiles', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  name: text('name').notNull().unique(),
  emoji: text('emoji').notNull(),
  createdAt: integer('created_at', { mode: 'timestamp' }).notNull()
})

export const libraries = sqliteTable('libraries', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  name: text('name').notNull(),
  path: text('path').notNull().unique(),
  type: text('type').notNull(), // 'movies' | 'shows'
  createdAt: integer('created_at', { mode: 'timestamp' }).notNull()
})

export const movies = sqliteTable('movies', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  title: text('title').notNull(),
  filePath: text('file_path').notNull().unique(),
  fileName: text('file_name').notNull(),
  fileSize: integer('file_size'),
  extension: text('extension'),
  createdAt: integer('created_at', { mode: 'timestamp' }).notNull(),
  updatedAt: integer('updated_at', { mode: 'timestamp' }).notNull(),
  // External metadata (opaque id from the metadata API)
  externalId: text('external_id'),
  year: integer('year'),
  overview: text('overview'),
  runtime: integer('runtime'),
  genres: text('genres'),
  rating: real('rating'),
  posterUrl: text('poster_url'),
  backdropUrl: text('backdrop_url'),
  trailerUrl: text('trailer_url')
})

export const shows = sqliteTable('shows', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  title: text('title').notNull(),
  folderPath: text('folder_path').notNull().unique(),
  externalId: text('external_id'),
  year: integer('year'),
  overview: text('overview'),
  genres: text('genres'),
  rating: real('rating'),
  posterUrl: text('poster_url'),
  backdropUrl: text('backdrop_url'),
  createdAt: integer('created_at', { mode: 'timestamp' }).notNull(),
  updatedAt: integer('updated_at', { mode: 'timestamp' }).notNull()
})

export const seasons = sqliteTable('seasons', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  showId: integer('show_id')
    .notNull()
    .references(() => shows.id),
  seasonNumber: integer('season_number').notNull(),
  name: text('name'),
  overview: text('overview'),
  posterUrl: text('poster_url'),
  episodeCount: integer('episode_count')
})

export const episodes = sqliteTable('episodes', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  showId: integer('show_id')
    .notNull()
    .references(() => shows.id),
  seasonId: integer('season_id')
    .notNull()
    .references(() => seasons.id),
  seasonNumber: integer('season_number').notNull(),
  episodeNumber: integer('episode_number').notNull(),
  title: text('title').notNull(),
  filePath: text('file_path').notNull().unique(),
  fileName: text('file_name').notNull(),
  fileSize: integer('file_size'),
  extension: text('extension'),
  externalId: text('external_id'),
  overview: text('overview'),
  runtime: integer('runtime'),
  stillUrl: text('still_url'),
  createdAt: integer('created_at', { mode: 'timestamp' }).notNull(),
  updatedAt: integer('updated_at', { mode: 'timestamp' }).notNull()
})

export const watchProgress = sqliteTable(
  'watch_progress',
  {
    id: integer('id').primaryKey({ autoIncrement: true }),
    profileId: integer('profile_id')
      .notNull()
      .references(() => profiles.id, { onDelete: 'cascade' }),
    movieId: integer('movie_id').references(() => movies.id, {
      onDelete: 'cascade'
    }),
    episodeId: integer('episode_id').references(() => episodes.id, {
      onDelete: 'cascade'
    }),
    currentTime: integer('current_time').notNull(),
    duration: integer('duration'),
    updatedAt: integer('updated_at', { mode: 'timestamp' }).notNull()
  },
  (table) => [
    uniqueIndex('watch_progress_profile_movie_idx').on(
      table.profileId,
      table.movieId
    ),
    uniqueIndex('watch_progress_profile_episode_idx').on(
      table.profileId,
      table.episodeId
    )
  ]
)

export const favorites = sqliteTable(
  'favorites',
  {
    id: integer('id').primaryKey({ autoIncrement: true }),
    profileId: integer('profile_id')
      .notNull()
      .references(() => profiles.id, { onDelete: 'cascade' }),
    movieId: integer('movie_id').references(() => movies.id, {
      onDelete: 'cascade'
    }),
    showId: integer('show_id').references(() => shows.id, {
      onDelete: 'cascade'
    }),
    createdAt: integer('created_at', { mode: 'timestamp' }).notNull()
  },
  (table) => [
    uniqueIndex('favorites_profile_movie_idx').on(table.profileId, table.movieId),
    uniqueIndex('favorites_profile_show_idx').on(table.profileId, table.showId)
  ]
)

export const authConfig = sqliteTable('auth_config', {
  id: integer('id').primaryKey(),
  passwordHash: text('password_hash'),
  updatedAt: integer('updated_at').notNull()
})

export const sessions = sqliteTable('sessions', {
  id: text('id').primaryKey(),
  createdAt: integer('created_at').notNull(),
  expiresAt: integer('expires_at').notNull(),
  lastSeenAt: integer('last_seen_at').notNull(),
  userAgent: text('user_agent')
})

export const settings = sqliteTable('settings', {
  key: text('key').primaryKey(),
  value: text('value').notNull(),
  updatedAt: integer('updated_at').notNull()
})

export const scanJobs = sqliteTable('scan_jobs', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  startedAt: integer('started_at', { mode: 'timestamp' }).notNull(),
  endedAt: integer('ended_at', { mode: 'timestamp' }),
  status: text('status').notNull(), // 'running' | 'done' | 'error'
  added: integer('added').notNull().default(0),
  updated: integer('updated').notNull().default(0),
  total: integer('total').notNull().default(0),
  errorMessage: text('error_message'),
  // JSON array of per-library results ({ added, error, libraryId, name,
  // status, total, updated }) so the scan page can show each library's
  // outcome after the scan finished or the page reloaded.
  libraryResults: text('library_results')
})

export const subtitles = sqliteTable('subtitles', {
  id: integer('id').primaryKey({ autoIncrement: true }),
  movieId: integer('movie_id').references(() => movies.id, {
    onDelete: 'cascade'
  }),
  episodeId: integer('episode_id').references(() => episodes.id, {
    onDelete: 'cascade'
  }),
  filePath: text('file_path').notNull(),
  language: text('language').notNull(), // ISO-639-1 code, or 'und' when unknown
  format: text('format').notNull() // 'srt' | 'vtt' | 'ass'
})

// Cached skip-segment lookups from TheIntroDB, one row per movie or episode.
// `sourceKey` records what the lookup was made for (e.g. "tmdb:1396:s1e1"), so
// a show that gets re-matched to a different TMDB id is fetched again.
export const skipSegments = sqliteTable(
  'skip_segments',
  {
    id: integer('id').primaryKey({ autoIncrement: true }),
    movieId: integer('movie_id').references(() => movies.id, {
      onDelete: 'cascade'
    }),
    episodeId: integer('episode_id').references(() => episodes.id, {
      onDelete: 'cascade'
    }),
    sourceKey: text('source_key').notNull(),
    // JSON array of { type, startSeconds, endSeconds }.
    segments: text('segments').notNull(),
    fetchedAt: integer('fetched_at', { mode: 'timestamp' }).notNull()
  },
  (table) => [
    uniqueIndex('skip_segments_movie_idx').on(table.movieId),
    uniqueIndex('skip_segments_episode_idx').on(table.episodeId)
  ]
)

export type AuthConfig = typeof authConfig.$inferSelect
export type NewAuthConfig = typeof authConfig.$inferInsert
export type Session = typeof sessions.$inferSelect
export type NewSession = typeof sessions.$inferInsert
export type Library = typeof libraries.$inferSelect
export type NewLibrary = typeof libraries.$inferInsert
export type Movie = typeof movies.$inferSelect
export type NewMovie = typeof movies.$inferInsert
export type Episode = typeof episodes.$inferSelect
export type NewEpisode = typeof episodes.$inferInsert
export type Season = typeof seasons.$inferSelect
export type NewSeason = typeof seasons.$inferInsert
export type Show = typeof shows.$inferSelect
export type NewShow = typeof shows.$inferInsert
export type WatchProgress = typeof watchProgress.$inferSelect
export type NewWatchProgress = typeof watchProgress.$inferInsert
export type Profile = typeof profiles.$inferSelect
export type NewProfile = typeof profiles.$inferInsert
export type Favorite = typeof favorites.$inferSelect
export type NewFavorite = typeof favorites.$inferInsert
export type Setting = typeof settings.$inferSelect
export type NewSetting = typeof settings.$inferInsert
export type ScanJob = typeof scanJobs.$inferSelect
export type NewScanJob = typeof scanJobs.$inferInsert
export type Subtitle = typeof subtitles.$inferSelect
export type NewSubtitle = typeof subtitles.$inferInsert
export type SkipSegmentLookup = typeof skipSegments.$inferSelect
export type NewSkipSegmentLookup = typeof skipSegments.$inferInsert
