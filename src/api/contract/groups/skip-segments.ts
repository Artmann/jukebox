import { HttpApiEndpoint, HttpApiGroup, HttpApiSchema } from '@effect/platform'
import { Schema } from 'effect'

import { BadRequestWire, NotFoundWire } from '../errors'
import { AuthMiddleware, ProfileMiddleware } from '../middleware'
import { SkipSegmentsResponse } from '../schemas'

// Skip times (intro, recap, credits, preview) for one movie or episode. A
// lookup that fails upstream answers with an empty list, so the player just
// shows no skip buttons.
export const skipSegmentsGroup = HttpApiGroup.make('skipSegments')
  .middleware(ProfileMiddleware)
  .middleware(AuthMiddleware)
  .add(
    HttpApiEndpoint.get(
      'getEpisodeSkipSegments'
    )`/skip-segments/episode/${HttpApiSchema.param('id', Schema.NumberFromString)}`
      .addSuccess(SkipSegmentsResponse)
      .addError(BadRequestWire)
      .addError(NotFoundWire)
  )
  .add(
    HttpApiEndpoint.get(
      'getMovieSkipSegments'
    )`/skip-segments/movie/${HttpApiSchema.param('id', Schema.NumberFromString)}`
      .addSuccess(SkipSegmentsResponse)
      .addError(BadRequestWire)
      .addError(NotFoundWire)
  )
